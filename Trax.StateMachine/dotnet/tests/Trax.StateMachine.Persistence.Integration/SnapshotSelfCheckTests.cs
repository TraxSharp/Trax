using AwesomeAssertions;
using Trax.StateMachine.Persistence.Integration.Fakes;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// The runtime self-check: a machine replays its committed differential corpus through its own engine, and a
/// host aggregates the results at startup (<see cref="SnapshotSelfCheck.Run"/>). Proves a machine with a
/// matching corpus reports no diffs, a tampered one reports them, a machine that declares no differential and ships
/// no corpus has nothing to check, one that declares a differential and ships none is reported, the default corpus is
/// read from the conventional embedded resource, and the aggregation is machine-prefixed. The fakes are parameterless with unique ids so the
/// assembly-scan discovery (which activates every IMachine) stays happy.
/// </summary>
public class SnapshotSelfCheckTests
{
    // A corpus the declarative turnstile reproduces exactly: a transition (Locked + Coin(quarter) -> Unlocked)
    // and a rejection (Locked + Push has no transition), so replay exercises both engine outcomes.
    private const string PassCorpus = """
        {"format":2,"machine":"self-check-pass","version":1,"givens":{"locked":{"state":"Locked","context":{}}},"noTransition":{"Locked":["Push"]},"cases":[{"given":"locked","trigger":"Coin","input":{"coin":"quarter"},"wire":"{\"machine\":\"self-check-pass\",\"version\":1,\"state\":\"Unlocked\",\"context\":{\"paidWith\":\"quarter\"}}"}]}
        """;

    // Same case, but the golden expects the wrong wire — the engine's real result diverges from it.
    private const string FailCorpus = """
        {"format":2,"machine":"self-check-fail","version":1,"givens":{"locked":{"state":"Locked","context":{}}},"noTransition":{},"cases":[{"given":"locked","trigger":"Coin","input":{"coin":"quarter"},"wire":"WRONG"}]}
        """;

    private sealed class SelfCheckPassMachine : Machine<TurnstileState, TurnstileTrigger>
    {
        protected override void Configure(IMachineBuilder<TurnstileState, TurnstileTrigger> m) =>
            DeclarativeTurnstileMachine.ConfigureTurnstile(m, "self-check-pass");

        public override string? Corpus => PassCorpus;
    }

    private sealed class SelfCheckFailMachine : Machine<TurnstileState, TurnstileTrigger>
    {
        protected override void Configure(IMachineBuilder<TurnstileState, TurnstileTrigger> m) =>
            DeclarativeTurnstileMachine.ConfigureTurnstile(m, "self-check-fail");

        public override string? Corpus => FailCorpus;
    }

    // Declares a differential and ships no corpus: its self-check would otherwise pass without checking anything.
    private sealed class SelfCheckMissingMachine : Machine<TurnstileState, TurnstileTrigger>
    {
        protected override void Configure(IMachineBuilder<TurnstileState, TurnstileTrigger> m)
        {
            DeclarativeTurnstileMachine.ConfigureTurnstile(m, "self-check-missing");
            m.Differential(d =>
                d.Sample(
                    TurnstileTrigger.Coin,
                    new DeclarativeTurnstileMachine.CoinInput { Coin = "quarter" }
                )
            );
        }
    }

    // Declares a differential and overrides nothing: Corpus reads machines/self-check-embedded/differential.json,
    // which the test project embeds under that LogicalName.
    private sealed class SelfCheckEmbeddedMachine : Machine<TurnstileState, TurnstileTrigger>
    {
        protected override void Configure(IMachineBuilder<TurnstileState, TurnstileTrigger> m)
        {
            DeclarativeTurnstileMachine.ConfigureTurnstile(m, "self-check-embedded");
            m.Differential(d =>
                d.Sample(
                    TurnstileTrigger.Coin,
                    new DeclarativeTurnstileMachine.CoinInput { Coin = "quarter" }
                )
            );
        }
    }

    [Test]
    public void SelfCheck_reports_a_machine_that_declares_a_differential_and_ships_no_corpus()
    {
        new SelfCheckMissingMachine()
            .SelfCheck()
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("declares a differential but ships no corpus")
            .And.Contain("machines/self-check-missing/differential.json");
    }

    [Test]
    public void Run_names_a_machine_that_declares_a_differential_and_ships_no_corpus()
    {
        SnapshotSelfCheck
            .Run(new IMachine[] { new SelfCheckPassMachine(), new SelfCheckMissingMachine() })
            .Should()
            .ContainSingle()
            .Which.Should()
            .StartWith("self-check-missing: ");
    }

    [Test]
    public void Corpus_is_read_from_the_conventional_embedded_resource_by_default()
    {
        var machine = new SelfCheckEmbeddedMachine();

        machine.Corpus.Should().Contain("\"machine\":\"self-check-embedded\"");
        machine.SelfCheck().Should().BeEmpty();
    }

    [Test]
    public void SelfCheck_returns_no_diffs_when_the_engine_reproduces_the_corpus()
    {
        new SelfCheckPassMachine().SelfCheck().Should().BeEmpty();
    }

    [Test]
    public void SelfCheck_reports_a_diff_when_the_engine_diverges_from_the_corpus()
    {
        new SelfCheckFailMachine()
            .SelfCheck()
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("Locked + Coin");
    }

    [Test]
    public void SelfCheck_is_empty_for_a_machine_that_ships_no_corpus()
    {
        new DeclarativeTurnstileMachine().SelfCheck().Should().BeEmpty();
    }

    [Test]
    public void Run_aggregates_diffs_across_machines_prefixed_by_name_and_skips_corpus_less_ones()
    {
        var machines = new IMachine[]
        {
            new DeclarativeTurnstileMachine(), // no differential, no corpus -> nothing to check
            new SelfCheckPassMachine(), // agrees -> no diff
            new SelfCheckFailMachine(), // diverges -> one diff
        };

        SnapshotSelfCheck
            .Run(machines)
            .Should()
            .ContainSingle()
            .Which.Should()
            .StartWith("self-check-fail: ");
    }

    [Test]
    public void Run_is_empty_when_no_machine_ships_a_corpus()
    {
        SnapshotSelfCheck
            .Run(new IMachine[] { new DeclarativeTurnstileMachine() })
            .Should()
            .BeEmpty();
    }
}
