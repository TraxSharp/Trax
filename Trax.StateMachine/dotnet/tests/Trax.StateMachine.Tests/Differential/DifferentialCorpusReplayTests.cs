using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Testing;
using Trax.StateMachine.Tests.Fakes;
using Trax.StateMachine.Tests.Helpers;

namespace Trax.StateMachine.Tests.Differential;

/// <summary>
/// Direct unit tests for <see cref="DifferentialCorpus.Replay{TState,TTrigger}"/> over an inline corpus,
/// so the replay logic is covered without the workspace-shared goldens (which are absent in this repo's
/// isolated CI, where the conformance test skips). Covers the transition-match, rejection-match, and both
/// mismatch (wire and reason) paths.
/// </summary>
public class DifferentialCorpusReplayTests
{
    // A minimal turnstile corpus the C# engine reproduces exactly: a guarded transition (with input), a
    // guard-failed rejection, and Locked + Push folded into noTransition.
    private const string MatchingCorpus = """
        {
          "format": 2,
          "machine": "turnstile",
          "version": 1,
          "givens": {
            "locked": {"state":"Locked","context":{}}
          },
          "noTransition": {
            "Locked": ["Push"]
          },
          "cases": [
            {"given":"locked","trigger":"Coin","input":{"coin":"quarter"},"wire":"{\"machine\":\"turnstile\",\"version\":1,\"state\":\"Unlocked\",\"context\":{\"paidWith\":\"quarter\"}}"},
            {"given":"locked","trigger":"Coin","input":{"coin":"penny"},"reason":"GUARD_FAILED"}
          ]
        }
        """;

    private const string WrongWireCorpus = """
        {
          "format": 2,
          "machine": "turnstile",
          "version": 1,
          "givens": { "locked": {"state":"Locked","context":{}} },
          "noTransition": {},
          "cases": [
            {"given":"locked","trigger":"Coin","input":{"coin":"quarter"},"wire":"WRONG"}
          ]
        }
        """;

    private const string WrongReasonCorpus = """
        {
          "format": 2,
          "machine": "turnstile",
          "version": 1,
          "givens": { "locked": {"state":"Locked","context":{}} },
          "noTransition": {},
          "cases": [
            {"given":"locked","trigger":"Push","reason":"WRONG"}
          ]
        }
        """;

    // A pair folded into noTransition that the engine does have an edge for: the replay must report it.
    private const string WrongFoldCorpus = """
        {
          "format": 2,
          "machine": "turnstile",
          "version": 1,
          "givens": { "locked": {"state":"Locked","context":{}} },
          "noTransition": { "Locked": ["Coin"] },
          "cases": []
        }
        """;

    [Test]
    public void Replay_returns_no_diffs_when_the_engine_reproduces_every_case()
    {
        var diffs = DifferentialCorpus.Replay(TestTurnstile.Machine, MatchingCorpus);
        diffs.Should().BeEmpty(string.Join('\n', diffs));
    }

    [Test]
    public void Replay_flags_a_folded_pair_the_engine_does_not_answer_with_no_transition()
    {
        var diffs = DifferentialCorpus.Replay(TestTurnstile.Machine, WrongFoldCorpus);
        diffs
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("Locked + Coin")
            .And.Contain("oracle rejected NO_TRANSITION");
    }

    [Test]
    public void Replay_refuses_a_corpus_of_any_other_format()
    {
        var unversioned = """{"machine":"turnstile","version":1,"cases":[]}""";
        var future = MatchingCorpus.Replace(
            "\"format\": 2",
            "\"format\": 3",
            StringComparison.Ordinal
        );

        DifferentialCorpus
            .Replay(TestTurnstile.Machine, unversioned)
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("format null");
        DifferentialCorpus
            .Replay(TestTurnstile.Machine, future)
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("format 3");
    }

    [Test]
    public void Replay_refuses_a_case_naming_a_given_the_corpus_does_not_hold()
    {
        var corpus = WrongReasonCorpus.Replace(
            "\"given\":\"locked\"",
            "\"given\":\"elsewhere\"",
            StringComparison.Ordinal
        );

        var replay = () => DifferentialCorpus.Replay(TestTurnstile.Machine, corpus);

        replay.Should().Throw<InvalidDataException>().WithMessage("*elsewhere*");
    }

    [Test]
    public void Replay_flags_a_case_whose_recorded_wire_disagrees()
    {
        var diffs = DifferentialCorpus.Replay(TestTurnstile.Machine, WrongWireCorpus);
        diffs
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("Coin")
            .And.Contain("oracle transitioned WRONG")
            .And.Contain("C# transitioned");
    }

    [Test]
    public void Outcome_triggers_apply_the_same_reduction_in_the_twin()
    {
        // The TypeScript twin enumerates the ingest machine from its IR, firing its outcome triggers
        // (Fetching.done with each sampled output, Fetching.failed, Fetching.cancelled) as events. The C# engine
        // replays those cases through its outcome path and must land in the same state with the same reduced
        // context, byte for byte. This is the pure half only: the twin holds no token, so a stale completion is
        // indistinguishable from a live one here.
        var file = FixturePaths.DifferentialFile("ingest");
        var corpus = File.ReadAllText(file);

        var outcomeCases = JsonNode
            .Parse(corpus)
            .NotNull()["cases"]
            .NotNull()
            .AsArray()
            .Where(c =>
                c.NotNull()["trigger"]
                    .NotNull()
                    .GetValue<string>()
                    .StartsWith("Fetching.", StringComparison.Ordinal)
            )
            .ToList();
        outcomeCases
            .Should()
            .Contain(
                c => c.NotNull()["wire"] != null,
                "the corpus must exercise the outcome reductions, not only their rejections"
            );

        var diffs = DifferentialCorpus.Replay(IngestMachine.Machine, corpus);

        diffs.Should().BeEmpty(string.Join('\n', diffs));
    }

    [Test]
    public void Replay_flags_a_case_whose_recorded_reason_disagrees()
    {
        var diffs = DifferentialCorpus.Replay(TestTurnstile.Machine, WrongReasonCorpus);
        diffs
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("Push")
            .And.Contain(RefusalCode.NoTransition.ToWire());
    }

    // A reminder corpus with a timer case: Review fires its timer into Expired; Idle has no timer, folded.
    private const string TimerCorpus = """
        {
          "format": 2,
          "machine": "reminder",
          "version": 1,
          "givens": {
            "idle": {"state":"Idle","context":{}},
            "review": {"state":"Review","context":{}}
          },
          "noTransition": {
            "Idle": ["Review.after"]
          },
          "cases": [
            {"given":"review","trigger":"Review.after","wire":"{\"machine\":\"reminder\",\"version\":1,\"state\":\"Expired\",\"context\":{}}"}
          ]
        }
        """;

    [Test]
    public void Timer_triggers_replay_through_AdvanceTimer()
    {
        var diffs = DifferentialCorpus.Replay(ReminderMachine.Machine, TimerCorpus);

        diffs
            .Should()
            .BeEmpty(
                "a timer case replays through AdvanceTimer, never Advance (Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md): "
                    + string.Join('\n', diffs)
            );
    }
}
