using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Core.Decisions;
using Trax.Core.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.Scheduler.Tests.Integration.Fakes.Decisions;
using Trax.Scheduler.Tests.Integration.Fakes.InvokedTrains;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests.InvokedTrains;

/// <summary>
/// A state a C# machine declares with <c>Decides&lt;TDecision&gt;</c> runs the same decide train a lexicon's decision
/// runs, through the work queue: the decider registered under the decision's key is asked about the judged field
/// alone, the answer fires the outcome declared for it, and a decider that keeps throwing takes the failed outcome
/// once its retries are spent. Beside <see cref="DecideTrainTests"/>, whose cluster is what runs the train, retries
/// it and delivers its outcome.
/// </summary>
[TestFixture(ClusterStore.Postgres)]
[TestFixture(ClusterStore.Sqlite)]
[NonParallelizable]
public class MachineDecidesTests(ClusterStore store)
{
    private const string Note = "Kim wants twelve blue widgets for the Tracker launch";

    // What the decider answers next, one entry per asking.
    private readonly Queue<Func<Answer?>> _script = new();

    private ScriptedDecider? _decider;

    private InvokeCluster? _cluster;

    // Serves the machine and queues its runs. No scheduler.
    private ClusterHost? _api;

    // Serves the machine too, so it runs the decide train, records decisions and delivers the outcome.
    private ClusterHost? _worker;

    [OneTimeSetUp]
    public async Task CreateCluster()
    {
        _decider = new ScriptedDecider()
            .Answer("widget-keep", _ => _script.Dequeue()())
            .Answer("widget-rush", _ => _script.Dequeue()())
            .Answer("widget-size", _ => _script.Dequeue()());
        _cluster = await InvokeCluster.Create(store);
        _api = _cluster
            .NotNull()
            .Host(machines: true, scheduler: false, configure: Decider, before: Deciding);
        _worker = _cluster
            .NotNull()
            .Host(
                machines: true,
                scheduler: true,
                configure: Decider,
                data: d => d.AddDecisionRecording(),
                before: Deciding
            );
    }

    // The machine with its decision, registered by the host ahead of the scan, which registers it without one.
    private static void Deciding(IServiceCollection services) =>
        services
            .AddSingleton<IMachine>(new WidgetReviewMachine(decides: true))
            .AddSingleton<IMachine>(new WidgetRushMachine(decides: true));

    private void Decider(IServiceCollection services) =>
        services.AddKeyedSingleton<IDecider>("default", _decider.NotNull());

    [OneTimeTearDown]
    public async Task DisposeCluster()
    {
        if (_api is not null)
            await _api.DisposeAsync();
        if (_worker is not null)
            await _worker.DisposeAsync();
        if (_cluster is not null)
            await _cluster.DisposeAsync();
    }

    [SetUp]
    public async Task Reset()
    {
        _script.Clear();
        await _cluster.NotNull().Reset();
    }

    [Test]
    public async Task An_answer_of_keep_fires_the_keep_outcome()
    {
        _script.Enqueue(() => new ChoiceAnswer("Keep", 0.9));
        var asked = _decider.NotNull().Requests.Count;
        var (user, id) = await Review();

        var run = await _worker.NotNull().DispatchAndRun(await Token(id));

        (await _worker.NotNull().Run(run)).TrainState.Should().Be(TrainState.Completed);
        (await State(id)).Should().Be(nameof(WidgetReviewState.Kept));
        (await Decisions(run))
            .Should()
            .ContainSingle("the answer is recorded as a feature's is")
            .Which.Answer.Should()
            .Contain("Keep");
        _decider
            .NotNull()
            .Requests.Skip(asked)
            .Should()
            .ContainSingle()
            .Which.State.Should()
            .BeOfType<DecisionAbout>()
            .Which.About.Should()
            .Be(Note, "the decider is asked about the judged field alone");
        user.Should().NotBeEmpty();
    }

    [Test]
    public async Task A_decider_that_throws_past_its_retries_fires_the_failed_outcome()
    {
        for (var i = 0; i < 5; i++)
            _script.Enqueue(() => throw new HttpRequestException("model endpoint returned 503"));
        var (_, id) = await Review();
        var token = await Token(id);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await _worker.NotNull().DispatchAndRun(token);
            if (attempt < 5)
            {
                (await State(id))
                    .Should()
                    .Be(nameof(WidgetReviewState.Reviewing), "an outage is retried");
                await Due(token);
            }
        }

        (await State(id))
            .Should()
            .Be(nameof(WidgetReviewState.Stuck), "five runs is as many as one asking gets");
        _script.Should().BeEmpty();
    }

    [Test]
    public async Task A_machine_registered_after_AddStateMachines_is_refused_for_its_decision()
    {
        var late = _cluster
            .NotNull()
            .Host(
                machines: true,
                scheduler: true,
                configure: s =>
                {
                    Decider(s);
                    s.AddSingleton<IMachine>(new WidgetReviewMachine(decides: true));
                },
                data: d => d.AddDecisionRecording()
            );

        await RefusedForItsDecision(late);
    }

    [Test]
    public async Task A_machine_registered_from_a_factory_is_refused_for_its_decision()
    {
        var factory = _cluster
            .NotNull()
            .Host(
                machines: true,
                scheduler: true,
                configure: Decider,
                data: d => d.AddDecisionRecording(),
                before: s =>
                    s.AddSingleton<IMachine, WidgetReviewMachine>(_ => new WidgetReviewMachine(
                        decides: true
                    ))
            );

        await RefusedForItsDecision(factory);
    }

    // The startup checks refuse the host with a message of their own, naming the machine, the decision and how to
    // register it, not the train its state invokes.
    private static async Task RefusedForItsDecision(ClusterHost host)
    {
        var act = async () =>
        {
            foreach (
                var check in host
                    .Services.GetServices<IHostedService>()
                    .OfType<IHostedLifecycleService>()
                    .Where(s =>
                        s.GetType().Name
                            is "InvokesStartupValidator"
                                or "DecidersStartupValidator"
                                or "DecisionRecordingStartupCheck"
                    )
            )
                await check.StartingAsync(CancellationToken.None).ConfigureAwait(false);
        };

        var refused = await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .ConfigureAwait(false);
        refused
            .Which.Message.Should()
            .Contain(
                $"The machine '{WidgetReviewMachine.MachineId}' decides 'widget-keep' in Reviewing, but "
                    + "AddStateMachines did not read it"
            )
            .And.Contain("before AddStateMachines")
            .And.NotContain(
                typeof(IDecideTrain).FullName.NotNull(),
                "the refusal names the registration, not the train"
            );
    }

    [Test]
    public async Task A_yes_over_its_bar_fires_the_yes_outcome_and_one_under_it_the_unsure_one()
    {
        _script.Enqueue(() => new YesNoAnswer(0.9));
        _script.Enqueue(() => new YesNoAnswer(0.7));
        _script.Enqueue(() => new YesNoAnswer(0.1));

        (await Rush(nameof(WidgetRushTrigger.Rush), nameof(WidgetRushState.Rushing)))
            .Should()
            .Be(nameof(WidgetRushState.Rushed));
        (await Rush(nameof(WidgetRushTrigger.Rush), nameof(WidgetRushState.Rushing)))
            .Should()
            .Be(nameof(WidgetRushState.Unsure), "a yes is taken only at 0.8 or more");
        (await Rush(nameof(WidgetRushTrigger.Rush), nameof(WidgetRushState.Rushing)))
            .Should()
            .Be(nameof(WidgetRushState.Waits));
    }

    [Test]
    public async Task A_score_fires_the_outcome_of_the_level_it_rounds_to()
    {
        _script.Enqueue(() => new ScoreAnswer(1.8, 0.9));
        _script.Enqueue(() => new ScoreAnswer(0.2, 0.9));

        (await Rush(nameof(WidgetRushTrigger.Size), nameof(WidgetRushState.Sizing)))
            .Should()
            .Be(nameof(WidgetRushState.Bulk));
        (await Rush(nameof(WidgetRushTrigger.Size), nameof(WidgetRushState.Sizing)))
            .Should()
            .Be(nameof(WidgetRushState.Small));
    }

    [Test]
    public async Task Either_answer_of_an_outcome_for_two_fires_that_outcome()
    {
        _script.Enqueue(() => new ScoreAnswer(0.2, 0.9));
        _script.Enqueue(() => new ScoreAnswer(1.0, 0.9));

        (await Rush(nameof(WidgetRushTrigger.Size), nameof(WidgetRushState.Sizing)))
            .Should()
            .Be(nameof(WidgetRushState.Small), "Few is one of the outcome's two answers");
        (await Rush(nameof(WidgetRushTrigger.Size), nameof(WidgetRushState.Sizing)))
            .Should()
            .Be(nameof(WidgetRushState.Small), "Some is the other");
    }

    // A rush machine entering its deciding state through trigger, the asking run, and the state its answer took.
    private async Task<string> Rush(string trigger, string deciding)
    {
        var (_, id) = await Enter(WidgetRushMachine.MachineId, trigger, deciding)
            .ConfigureAwait(false);
        var token = await Token(id, WidgetRushMachine.MachineId).ConfigureAwait(false);
        var run = await _worker.NotNull().DispatchAndRun(token).ConfigureAwait(false);
        (await _worker.NotNull().Run(run).ConfigureAwait(false))
            .TrainState.Should()
            .Be(TrainState.Completed);
        return await State(id, WidgetRushMachine.MachineId).ConfigureAwait(false);
    }

    // A user's request, seeded in New and moved into Reviewing, which queues the asking.
    private Task<(string User, Guid Id)> Review() =>
        Enter(
            WidgetReviewMachine.MachineId,
            nameof(WidgetReviewTrigger.Review),
            nameof(WidgetReviewState.Reviewing)
        );

    // A user's request to machine, seeded in New and moved by trigger into deciding, which queues the asking.
    private async Task<(string User, Guid Id)> Enter(
        string machine,
        string trigger,
        string deciding
    )
    {
        var user = "user-" + Guid.NewGuid().ToString("N");
        var id = Guid.NewGuid();
        var services = _api.NotNull().Services;
        await StepMachine
            .Seed(services, user, id, machine, "New", new JsonObject { ["note"] = Note })
            .ConfigureAwait(false);
        var scope = services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        (
            await scope
                .ServiceProvider.GetRequiredService<ISnapshotMachineRegistry>()
                .Service(machine)
                .NotNull()
                .Advance(user, id, trigger, cancellationToken: CancellationToken.None)
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>()
            .Which.Snapshot.State.Should()
            .Be(deciding);
        return (user, id);
    }

    private async Task<string> Token(Guid id, string machine = WidgetReviewMachine.MachineId)
    {
        var row = (await _api.NotNull().Row(id, machine).ConfigureAwait(false)).NotNull();
        return row.InvokeToken.NotNull();
    }

    private async Task<string> State(Guid id, string machine = WidgetReviewMachine.MachineId) =>
        (await _api.NotNull().Row(id, machine).ConfigureAwait(false)).NotNull().State;

    // The requeued asking, due now rather than after its backoff.
    private async Task Due(string token)
    {
        var scope = _api.NotNull().Services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .WorkQueues.Where(w => w.ExternalId == token)
            .ExecuteUpdateAsync(
                s => s.SetProperty(w => w.ScheduledAt, (DateTime?)null),
                CancellationToken.None
            )
            .ConfigureAwait(false);
    }

    private async Task<List<Trax.Effect.Models.RecordedDecision.RecordedDecision>> Decisions(
        long runId
    )
    {
        var scope = _worker.NotNull().Services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        return await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .RecordedDecisions.AsNoTracking()
            .Where(d => d.MetadataId == runId)
            .ToListAsync(CancellationToken.None)
            .ConfigureAwait(false);
    }
}
