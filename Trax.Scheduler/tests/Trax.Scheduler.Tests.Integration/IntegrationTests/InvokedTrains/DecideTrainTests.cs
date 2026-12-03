using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Core.Decisions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.Effect.Models.RecordedDecision;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests.InvokedTrains;

/// <summary>
/// A state that makes a decision a lexicon declares runs the library's decide train through the work queue, as any
/// invoked train runs: the decider registered under the decision's key is asked about the judged field alone, every
/// answer is recorded on the run, and the state takes the outcome the answer names. A decider that throws is asked
/// again through the work queue; an answer that does not fit, and a decider that keeps failing, take the failed
/// outcome. A worker that does not serve the machines never runs it.
/// </summary>
[TestFixture(ClusterStore.Postgres)]
[TestFixture(ClusterStore.Sqlite)]
[NonParallelizable]
public class DecideTrainTests(ClusterStore store)
{
    private const string Machine = "ticket";

    private const string Message = "I want my money back for order 1234";

    // What the decider answers next, one entry per asking.
    private readonly Queue<Func<Answer?>> _script = new();

    private ScriptedDecider? _decider;

    private string? _dir;

    private InvokeCluster? _cluster;

    // Serves the machine and queues its runs. No scheduler.
    private ClusterHost? _api;

    // Serves the machine too, so it runs the decide train, records decisions and delivers the outcome.
    private ClusterHost? _worker;

    [OneTimeSetUp]
    public async Task CreateCluster()
    {
        _dir = await TicketMachines.Write();
        _decider = new ScriptedDecider().Answer("ticket-route", _ => _script.Dequeue()());
        _cluster = await InvokeCluster.Create(store);
        _api = _cluster
            .NotNull()
            .Host(
                machines: true,
                scheduler: false,
                configure: Decider,
                options: o => o.ServeFeatures(_dir.NotNull())
            );
        _worker = _cluster
            .NotNull()
            .Host(
                machines: true,
                scheduler: true,
                configure: Decider,
                options: o => o.ServeFeatures(_dir.NotNull()),
                data: d => d.AddDecisionRecording()
            );
    }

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
        if (_dir is not null)
            Directory.Delete(_dir, recursive: true);
    }

    [SetUp]
    public async Task Reset()
    {
        _script.Clear();
        await _cluster.NotNull().Reset();
    }

    [Test]
    public async Task An_answer_over_its_bar_takes_its_outcome_and_is_recorded()
    {
        _script.Enqueue(() => new ChoiceAnswer("Refund", 0.8));
        var asked = _decider.NotNull().Requests.Count;
        var id = await Send(NewUser());

        var run = await _worker.NotNull().DispatchAndRun(await Token(id));

        (await _worker.NotNull().Run(run)).TrainState.Should().Be(TrainState.Completed);
        (await State(id)).Should().Be("Refunding");
        var decision = (await Decisions(run)).Should().ContainSingle().Subject;
        decision.Answer.Should().Contain("Refund");
        decision.Refused.Should().BeNull();

        var request = _decider.NotNull().Requests.Skip(asked).Should().ContainSingle().Subject;
        request
            .State.Should()
            .BeOfType<DecisionAbout>()
            .Which.About.Should()
            .Be(Message, "the decider is asked about the judged field");
        JsonSerializer
            .Serialize(
                request.State,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    RespectNullableAnnotations = true,
                    RespectRequiredConstructorParameters = true,
                }
            )
            .Should()
            .Be(
                JsonSerializer.Serialize(new { about = Message }),
                "nothing else of the instance reaches the decider, nor the question twice"
            );
    }

    [Test]
    public async Task An_answer_under_its_options_bar_is_unsure()
    {
        _script.Enqueue(() => new ChoiceAnswer("Refund", 0.6));
        var id = await Send(NewUser());

        var run = await _worker.NotNull().DispatchAndRun(await Token(id));

        (await State(id)).Should().Be("WithPerson", "Refund needs 0.7, so 0.6 is unsure");
        (await Decisions(run))
            .Should()
            .ContainSingle("an unsure answer is a decision too")
            .Which.Answer.Should()
            .Contain("Refund");
    }

    [Test]
    public async Task A_decider_that_throws_is_asked_again_through_the_work_queue()
    {
        _script.Enqueue(() => throw new HttpRequestException("model endpoint returned 503"));
        _script.Enqueue(() => throw new HttpRequestException("model endpoint returned 429"));
        _script.Enqueue(() => new ChoiceAnswer("Refund", 0.9));
        var id = await Send(NewUser());
        var token = await Token(id);

        var runs = new List<long>();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            runs.Add(await _worker.NotNull().DispatchAndRun(token));
            (await _worker.NotNull().Run(runs[^1])).TrainState.Should().Be(TrainState.Failed);
            (await State(id)).Should().Be("Triaging", "an outage is not the decision's failure");
            var entry = (await _worker.NotNull().Entry(token)).NotNull();
            entry.Status.Should().Be(WorkQueueStatus.Queued, "the asking is queued again");
            entry.ScheduledAt.Should().NotBeNull("it waits before it is asked again");
            await Due(token);
        }
        runs.Add(await _worker.NotNull().DispatchAndRun(token));

        (await State(id)).Should().Be("Refunding");
        (await Token(id, allowNone: true)).Should().BeNull("the asking has ended");
        (await Decisions(runs[^1]))
            .Should()
            .ContainSingle()
            .Which.Answer.Should()
            .Contain("Refund");
        (await Decisions(runs[0])).Should().BeEmpty("a decider that threw gave no answer");
    }

    [Test]
    public async Task A_decider_that_keeps_failing_takes_the_failed_outcome_after_its_last_run()
    {
        for (var i = 0; i < 5; i++)
            _script.Enqueue(() => throw new HttpRequestException("model endpoint returned 503"));
        var id = await Send(NewUser());
        var token = await Token(id);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await _worker.NotNull().DispatchAndRun(token);
            if (attempt < 5)
                await Due(token);
        }

        (await State(id)).Should().Be("Stuck", "five runs is as many as one asking gets");
        _script.Should().BeEmpty();
    }

    [Test]
    public async Task An_answer_that_is_not_an_option_takes_the_failed_outcome_and_is_not_retried()
    {
        _script.Enqueue(() => new ChoiceAnswer("Banana", 0.99));
        var id = await Send(NewUser());
        var token = await Token(id);

        var run = await _worker.NotNull().DispatchAndRun(token);

        (await State(id)).Should().Be("Stuck", "asking again cannot make the answer fit");
        (await _worker.NotNull().Entry(token))
            .NotNull()
            .Status.Should()
            .Be(WorkQueueStatus.Dispatched, "a refused answer is not queued again");
        (await Decisions(run))
            .Should()
            .ContainSingle("the refused answer is recorded beside the failure")
            .Which.Refused.Should()
            .NotBeNull();
    }

    [Test]
    public async Task A_worker_that_does_not_serve_the_machines_never_runs_the_asking()
    {
        var bare = _cluster
            .NotNull()
            .Host(
                machines: false,
                scheduler: true,
                configure: Decider,
                data: d => d.AddDecisionRecording()
            );
        var asked = _decider.NotNull().Requests.Count;
        var id = await Send(NewUser());
        var token = await Token(id);

        var act = () => bare.Dispatch(token);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage(
                "*Queued*",
                "a worker that does not register the train leaves it for one that does"
            );
        _decider.NotNull().Requests.Count.Should().Be(asked);
        (await State(id)).Should().Be("Triaging");
    }

    [Test]
    public async Task A_worker_that_serves_the_machines_passes_every_startup_check()
    {
        foreach (var check in StartupChecks(_worker.NotNull()))
            await check.StartingAsync(CancellationToken.None);

        // The mediator's chain check reads every train this fixture's assembly registers, some of them broken on
        // purpose, so only the decide train is held to it here.
        var chains = _worker
            .NotNull()
            .Services.GetServices<IHostedService>()
            .OfType<IHostedLifecycleService>()
            .Single(s =>
                string.Equals(
                    s.GetType().Name,
                    "TrainChainStartupValidator",
                    StringComparison.Ordinal
                )
            );
        try
        {
            await chains.StartingAsync(CancellationToken.None);
        }
        catch (TrainException e)
        {
            e.Message.Should().NotContain(nameof(IDecideTrain));
        }
    }

    [Test]
    public async Task A_worker_that_serves_a_decision_and_records_none_is_refused()
    {
        var unrecorded = _cluster
            .NotNull()
            .Host(
                machines: true,
                scheduler: true,
                configure: Decider,
                options: o => o.ServeFeatures(_dir.NotNull())
            );

        var act = async () =>
        {
            foreach (var check in StartupChecks(unrecorded))
                await check.StartingAsync(CancellationToken.None).ConfigureAwait(false);
        };

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{typeof(IDecideTrain).FullName}*AddDecisionRecording*");
    }

    // The checks a host runs before it starts anything that a decision answers to: its invoke, its deciders and the
    // recording of its answers.
    private static IEnumerable<IHostedLifecycleService> StartupChecks(ClusterHost host) =>
        host
            .Services.GetServices<IHostedService>()
            .OfType<IHostedLifecycleService>()
            .Where(s =>
                s.GetType().Name
                    is "InvokesStartupValidator"
                        or "DecidersStartupValidator"
                        or "DecisionRecordingStartupCheck"
            );

    private async Task<Guid> Send(string user)
    {
        var scope = _api.NotNull().Services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var service = scope
            .ServiceProvider.GetRequiredService<ISnapshotMachineRegistry>()
            .Service(Machine)
            .NotNull();
        var id = (
            await service
                .Start(new Actor.Client(user), new JsonObject(), "s1", CancellationToken.None)
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<StartOutcome.Started>()
            .Subject.Id;
        (
            await service
                .Advance(
                    new Actor.Client(user),
                    id,
                    "Send",
                    new JsonObject { ["message"] = Message },
                    "a1",
                    CancellationToken.None
                )
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>()
            .Which.Snapshot.State.Should()
            .Be("Triaging");
        return id;
    }

    private async Task<string> Token(Guid id) =>
        (await Token(id, allowNone: false).ConfigureAwait(false)).NotNull();

    private async Task<string?> Token(Guid id, bool allowNone)
    {
        var row = (await _api.NotNull().Row(id, Machine).ConfigureAwait(false)).NotNull();
        if (!allowNone)
            row.InvokeToken.Should().NotBeNull();
        return row.InvokeToken;
    }

    private async Task<string> State(Guid id) =>
        (await _api.NotNull().Row(id, Machine).ConfigureAwait(false)).NotNull().State;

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

    private async Task<List<RecordedDecision>> Decisions(long runId)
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

    private static string NewUser() => "user-" + Guid.NewGuid().ToString("N");
}
