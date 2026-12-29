using System.Globalization;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Effect.Enums;
using Trax.Effect.Exceptions;
using Trax.Effect.Extensions;
using Trax.Effect.Tests.Integration.Fakes.Trains;
using Trax.Effect.Tests.Integration.Fixtures;

namespace Trax.Effect.Tests.Integration.IntegrationTests;

/// <summary>
/// A service train whose row names a run to resume (<c>resume_from</c>, and <c>resume_at</c> when
/// an operator named a step) reads that run's lineage from <c>trax.checkpoint</c> and skips to its
/// latest checkpoint, on each data provider. A lineage of resumes is followed back to the nearest
/// checkpoint, and a resume that can no longer be trusted runs the chain from the top, saying why.
///
/// <para>Enforces Trax.Docs/adr/0047-a-checkpoint-stores-a-state-the-train-declares-and-a-resume-skips-to-it.md.</para>
/// </summary>
[TestFixture(CheckpointStoreKind.Postgres)]
[TestFixture(CheckpointStoreKind.Sqlite)]
[TestFixture(CheckpointStoreKind.InMemory)]
[NonParallelizable]
[Property("adr", Adr)]
public class ServiceTrainResumeTests(CheckpointStoreKind store)
{
    private const string Adr =
        "Trax.Docs/adr/0047-a-checkpoint-stores-a-state-the-train-declares-and-a-resume-skips-to-it.md";

    private static readonly string[] EveryStep =
    [
        nameof(PlanResearch),
        nameof(SearchPapers),
        nameof(FetchFullTexts),
        nameof(ScoreFindings),
        nameof(Summarize),
    ];

    private readonly ScriptedResearchDecider _decider = new();
    private CheckpointHost? _host;
    private readonly List<long> _runs = [];

    [OneTimeSetUp]
    public void CreateHost() =>
        _host = CheckpointHost.Create(
            store,
            _decider,
            services =>
                services
                    .AddScopedTraxRoute<IResearchTrain, ResearchTrain>()
                    .AddScopedTraxRoute<ICountingResearchTrain, CountingResearchTrain>()
                    .AddScopedTraxRoute<IReadsVaultRouteTrain, ReadsVaultRouteTrain>()
        );

    [OneTimeTearDown]
    public async Task DisposeHost()
    {
        if (_host is not null)
            await _host.DisposeAsync();
    }

    [SetUp]
    public void Reset()
    {
        CheckpointProbe.Reset();
        _decider.Reset();
        _runs.Clear();
        _host.NotNull().Logs.Clear();
    }

    [TearDown]
    public async Task DeleteRuns()
    {
        CheckpointProbe.Reset();
        await _host.NotNull().Delete([.. _runs]);
    }

    [Test]
    public async Task A_run_naming_a_failed_run_skips_to_its_latest_checkpoint()
    {
        var failed = await Crash(nameof(Summarize));

        var resumed = await Run(resumeFrom: failed.Id);

        resumed.TrainState.Should().Be(TrainState.Completed, resumed.FailureReason);
        CheckpointProbe
            .Ran.Should()
            .Equal(
                [nameof(Summarize)],
                $"every step before the latest checkpoint is skipped ({Adr})"
            );
        _decider.Asked.Should().Be(0, "a skipped routing step asks no decider");
        resumed.ResumeFrom.Should().Be(failed.Id);
        (await _host.NotNull().Checkpoints(resumed.Id))
            .Should()
            .BeEmpty("a completed run keeps none");
    }

    [Test]
    public async Task A_resume_at_a_named_step_skips_to_it()
    {
        var failed = await Crash(nameof(Summarize));

        var resumed = await Run(resumeFrom: failed.Id, resumeAt: "ScoreFindings#0");

        resumed.TrainState.Should().Be(TrainState.Completed, resumed.FailureReason);
        CheckpointProbe.Ran.Should().Equal([nameof(ScoreFindings), nameof(Summarize)]);
    }

    [Test]
    public async Task A_lineage_of_two_resumes_picks_the_nearest_checkpoint()
    {
        // The first run reaches only the first checkpoint; the run resuming it writes the second
        // and fails after it; the run resuming that one starts after the second.
        var first = await Crash(nameof(ScoreFindings));
        (await _host.NotNull().Checkpoints(first.Id)).Should().ContainSingle();

        CheckpointProbe.Reset();
        CheckpointProbe.FailIn = nameof(Summarize);
        var second = await Run(resumeFrom: first.Id);
        second.TrainState.Should().Be(TrainState.Failed);
        CheckpointProbe.Ran.Should().Equal([nameof(ScoreFindings), nameof(Summarize)]);
        (await _host.NotNull().Checkpoints(second.Id))
            .Select(c => c.NodeId)
            .Should()
            .Equal(
                ["Checkpoint<Scored>#0"],
                "a resumed run writes only the checkpoints after its point"
            );

        CheckpointProbe.Reset();
        var third = await Run(resumeFrom: second.Id);

        third.TrainState.Should().Be(TrainState.Completed, third.FailureReason);
        CheckpointProbe
            .Ran.Should()
            .Equal([nameof(Summarize)], $"the second run's checkpoint is the nearest ({Adr})");
    }

    [Test]
    public async Task A_second_failure_before_any_new_checkpoint_resumes_from_the_same_one()
    {
        var first = await Crash(nameof(ScoreFindings));

        CheckpointProbe.Reset();
        CheckpointProbe.FailIn = nameof(ScoreFindings);
        var second = await Run(resumeFrom: first.Id);
        second.TrainState.Should().Be(TrainState.Failed);
        (await _host.NotNull().Checkpoints(second.Id)).Should().BeEmpty();

        CheckpointProbe.Reset();
        var third = await Run(resumeFrom: second.Id);

        third.TrainState.Should().Be(TrainState.Completed, third.FailureReason);
        CheckpointProbe
            .Ran.Should()
            .Equal(
                [nameof(ScoreFindings), nameof(Summarize)],
                $"the first run's checkpoint is followed back through resume_from ({Adr})"
            );
    }

    [Test]
    public async Task A_retry_whose_checkpoint_no_longer_matches_runs_from_the_top_with_a_warning()
    {
        var failed = await Crash(nameof(Summarize));
        await _host.NotNull().Tamper(failed.Id, row => row.ChainHash = new string('0', 64));

        var resumed = await Run(
            resumeFrom: failed.Id,
            manifestId: await _host.NotNull().Manifest()
        );

        resumed.TrainState.Should().Be(TrainState.Completed, resumed.FailureReason);
        CheckpointProbe.Ran.Should().Equal(EveryStep, $"a full rerun stays possible ({Adr})");
        var refusal = string.Create(
            CultureInfo.InvariantCulture,
            $"cannot resume run ({failed.Id}) and runs from the top"
        );
        _host
            .NotNull()
            .Logs.Should()
            .Contain(l =>
                l.Level == LogLevel.Warning && l.Message.Contains(refusal, StringComparison.Ordinal)
            );
    }

    [Test]
    public async Task A_retry_of_a_run_with_no_checkpoint_runs_from_the_top_with_a_warning()
    {
        var failed = await Crash(nameof(FetchFullTexts));
        (await _host.NotNull().Checkpoints(failed.Id)).Should().BeEmpty();

        var resumed = await Run(
            resumeFrom: failed.Id,
            manifestId: await _host.NotNull().Manifest()
        );

        resumed.TrainState.Should().Be(TrainState.Completed, resumed.FailureReason);
        CheckpointProbe.Ran.Should().Equal(EveryStep);
        _host
            .NotNull()
            .Logs.Should()
            .Contain(l => l.Level == LogLevel.Warning && l.Message.Contains("runs from the top"));
    }

    [Test]
    public async Task An_operators_resume_refused_at_start_fails_with_the_refusal_instead_of_running_from_the_top()
    {
        var failed = await Crash(nameof(Summarize));
        await _host.NotNull().Tamper(failed.Id, row => row.ChainHash = new string('0', 64));

        var resumed = await Run(resumeFrom: failed.Id);

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureException.Should().Be(nameof(ResumeRefusedException), Adr);
        resumed.FailureClass.Should().Be(FailureClass.Permanent);
        resumed.FailureReason.Should().Contain("different version of the chain");
        CheckpointProbe.Ran.Should().BeEmpty("a resume was asked for, not a fresh run");
    }

    [TestCase("null", "the stored state is null")]
    [TestCase("[1, 2]", "could not be converted")]
    public async Task A_resume_whose_checkpoint_state_cannot_be_read_back_fails_with_the_refusal(
        string stored,
        string why
    )
    {
        // The hashes still match, so the verdict allows the resume; only reading the state back finds
        // that the row holds nothing a step can start from.
        var failed = await Crash(nameof(Summarize));
        await _host.NotNull().Tamper(failed.Id, row => row.State = stored);

        var resumed = await Run(resumeFrom: failed.Id);

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureException.Should().Be(nameof(ResumeRefusedException), Adr);
        resumed.FailureReason.Should().Contain("could not be read back as").And.Contain(why);
        CheckpointProbe.Ran.Should().BeEmpty("no step runs on a state it could not restore");
    }

    [Test]
    public async Task An_operators_resume_of_a_run_with_no_checkpoint_fails_with_the_refusal()
    {
        var failed = await Crash(nameof(FetchFullTexts));

        var resumed = await Run(resumeFrom: failed.Id);

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureException.Should().Be(nameof(ResumeRefusedException));
        resumed.FailureReason.Should().Contain("no checkpoint");
        CheckpointProbe.Ran.Should().BeEmpty();
    }

    [Test]
    public async Task A_resume_on_another_input_is_refused()
    {
        var failed = await Crash(nameof(Summarize));

        var resumed = await Run(resumeFrom: failed.Id, input: "trees");

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureException.Should().Be(nameof(ResumeRefusedException));
        resumed.FailureReason.Should().Contain("different input", Adr);
        CheckpointProbe.Ran.Should().BeEmpty("no checkpoint of another input is restored");
    }

    [Test]
    public async Task A_retry_on_another_input_runs_from_the_top()
    {
        var failed = await Crash(nameof(Summarize));

        var resumed = await Run(
            resumeFrom: failed.Id,
            input: "trees",
            manifestId: await _host.NotNull().Manifest()
        );

        resumed.TrainState.Should().Be(TrainState.Completed, resumed.FailureReason);
        CheckpointProbe.Ran.Should().Equal(EveryStep);
    }

    [Test]
    public async Task A_resume_naming_a_run_of_another_train_is_refused()
    {
        var failed = await Crash(nameof(Summarize));

        var (resumed, _) = await _host.NotNull().Run<ICountingResearchTrain>("graphs", failed.Id);
        _runs.Add(resumed.Id);

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureReason.Should().Contain("is a run of train");
        CheckpointProbe.Ran.Should().BeEmpty();
    }

    [Test]
    public async Task A_resume_naming_a_completed_run_is_refused()
    {
        var completed = await Run();
        completed.TrainState.Should().Be(TrainState.Completed);
        CheckpointProbe.Reset();

        var resumed = await Run(resumeFrom: completed.Id);

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureReason.Should().Contain("only a failed or cancelled run can be resumed");
        CheckpointProbe.Ran.Should().BeEmpty();
    }

    [Test]
    public async Task A_run_whose_resume_already_completed_cannot_be_resumed_again()
    {
        var failed = await Crash(nameof(Summarize));
        var first = await Run(resumeFrom: failed.Id);
        first.TrainState.Should().Be(TrainState.Completed, first.FailureReason);
        CheckpointProbe.Reset();

        var second = await Run(resumeFrom: failed.Id);

        second.TrainState.Should().Be(TrainState.Failed);
        second.FailureReason.Should().Contain("already completed", Adr);
        CheckpointProbe.Ran.Should().BeEmpty("the work was done by the first resume");
    }

    [Test]
    public async Task A_resume_while_another_resume_of_the_run_is_in_progress_is_refused()
    {
        var failed = await Crash(nameof(Summarize));
        CheckpointProbe.FailIn = nameof(Summarize);
        var running = await Run(resumeFrom: failed.Id);
        CheckpointProbe.Reset();
        await _host.NotNull().SetState(running.Id, TrainState.InProgress);

        var second = await Run(resumeFrom: failed.Id);

        second.TrainState.Should().Be(TrainState.Failed);
        second.FailureException.Should().Be(nameof(ResumeRefusedException));
        second
            .FailureReason.Should()
            .Contain(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"run {running.Id} is already resuming run {failed.Id}"
                )
            );
        CheckpointProbe.Ran.Should().BeEmpty("the steps after the checkpoint are the first's");

        await _host.NotNull().SetState(running.Id, TrainState.Failed);
        var third = await Run(resumeFrom: failed.Id);
        third
            .TrainState.Should()
            .Be(TrainState.Completed, "once the first resume ended, the run may be resumed again");
    }

    [Test]
    public async Task A_resume_past_a_step_reading_a_withheld_route_is_refused_before_it_runs()
    {
        // The checkpoint keeps no route of the sensitive vault, so a step after it that reads
        // that route has nothing to read on resume.
        CheckpointProbe.FailIn = nameof(ReadVaultRoute);
        var (failed, _) = await _host.NotNull().Run<IReadsVaultRouteTrain>("graphs");
        _runs.Add(failed.Id);
        failed.TrainState.Should().Be(TrainState.Failed);
        CheckpointProbe.Reset();

        var (resumed, _) = await _host.NotNull().Run<IReadsVaultRouteTrain>("graphs", failed.Id);
        _runs.Add(resumed.Id);

        resumed.TrainState.Should().Be(TrainState.Failed);
        resumed.FailureException.Should().Be(nameof(ResumeRefusedException), Adr);
        resumed.FailureReason.Should().Contain("TrackTaken");
        CheckpointProbe.Ran.Should().BeEmpty("the refusal comes before any step runs");
    }

    private async Task<Models.Metadata.Metadata> Crash(string junction)
    {
        CheckpointProbe.FailIn = junction;
        var failed = await Run().ConfigureAwait(false);
        failed.TrainState.Should().Be(TrainState.Failed);
        CheckpointProbe.Reset();
        _decider.Asked = 0;
        return failed;
    }

    private async Task<Models.Metadata.Metadata> Run(
        long? resumeFrom = null,
        string? resumeAt = null,
        string input = "graphs",
        long? manifestId = null
    )
    {
        var (run, _) = await _host
            .NotNull()
            .Run<IResearchTrain>(input, resumeFrom, resumeAt, manifestId)
            .ConfigureAwait(false);
        _runs.Add(run.Id);
        return run;
    }
}
