using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Tests.Fakes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// A guard that reads the time of the move: the window machine's <c>SendReturn</c> holds within 30 days of delivery.
/// Both C# engines read the time from the <see cref="Facts"/> they are given, count the rule as failed without it, and
/// a state's requirement may not read it at all.
/// </summary>
public class AgeRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static Snapshot Delivered(string at) =>
        new()
        {
            Machine = "window",
            Version = 1,
            State = "Delivered",
            Context = new JsonObject { ["deliveredAt"] = at },
        };

    private static IEnumerable<Func<Snapshot, Facts, AdvanceResult>> Engines()
    {
        yield return (s, f) => WindowMachine.Built.Engine.Advance(s, "SendReturn", input: null, f);
        var ir = new IrMachine(
            JsonNode.Parse(IrExporter.Export(WindowMachine.Built)).NotNull().AsObject()
        );
        yield return (s, f) => ir.Advance(s, "SendReturn", input: null, f);
    }

    [TestCaseSource(nameof(Engines))]
    public void A_return_inside_the_window_moves(Func<Snapshot, Facts, AdvanceResult> advance) =>
        advance(Delivered("2026-11-20T12:00:00Z"), new Facts(Now))
            .Should()
            .BeOfType<AdvanceResult.Transitioned>();

    [TestCaseSource(nameof(Engines))]
    public void A_return_past_the_window_is_refused_with_its_message(
        Func<Snapshot, Facts, AdvanceResult> advance
    ) =>
        advance(Delivered("2026-11-16T12:00:00Z"), new Facts(Now))
            .Should()
            .BeEquivalentTo(
                new AdvanceResult.Rejected(RefusalCode.GuardFailed, WindowMachine.Closed)
            );

    [TestCaseSource(nameof(Engines))]
    public void Without_the_time_of_the_move_the_rule_counts_as_failed(
        Func<Snapshot, Facts, AdvanceResult> advance
    ) =>
        advance(Delivered("2026-11-20T12:00:00Z"), Facts.None)
            .Should()
            .BeOfType<AdvanceResult.Rejected>();

    [Test]
    public void A_state_requirement_may_not_read_the_time()
    {
        var m = new MachineBuilder<WindowState, WindowTrigger>();
        var requiring = () =>
            m.In(WindowState.Returning)
                .Requires(
                    Field((WindowMachine.WindowContext c) => c.DeliveredAt)
                        .Within(TimeSpan.FromDays(1))
                );

        requiring.Should().Throw<InvalidOperationException>().WithMessage("*compares an age*");
    }

    [Test]
    public void A_lookup_is_read_from_the_facts_and_fails_without_them()
    {
        var engine = LookupMachine.Built.Engine;
        var start = new Snapshot
        {
            Machine = "lookup",
            Version = 1,
            State = "Delivered",
            Context = new JsonObject(),
        };
        var given = new Facts(Now)
        {
            Lookups = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
            {
                ["deliveredAt"] = "2026-11-20T12:00:00Z",
            },
        };

        engine
            .Advance(start, "SendReturn", input: null, given)
            .Should()
            .BeOfType<AdvanceResult.Transitioned>();
        engine
            .Advance(start, "SendReturn", input: null, new Facts(Now))
            .Should()
            .BeOfType<AdvanceResult.Rejected>();
    }

    [Test]
    public void The_exported_rule_says_its_duration_as_the_IR_does() =>
        JsonNode
            .Parse(IrExporter.Export(WindowMachine.Built))
            .NotNull()["transitions"]
            .NotNull()[0]
            .NotNull()["guard"]
            .NotNull()["value"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("P30D");
}
