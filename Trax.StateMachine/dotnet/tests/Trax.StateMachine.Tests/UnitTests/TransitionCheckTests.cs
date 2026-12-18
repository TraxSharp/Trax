using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Tests.Fakes;

namespace Trax.StateMachine.Tests.UnitTests;

/// <summary>
/// A move with several conditions, each with its own message: the gift machine's <c>SetAddress</c> needs an address
/// (the guard) and a short gift message (a check after it). Both C# engines take the move only when every condition
/// holds, and refuse it with the message of the condition that failed.
/// </summary>
public class TransitionCheckTests
{
    private static readonly Snapshot Cart = new()
    {
        Machine = "gift",
        Version = 1,
        State = "Cart",
        Context = new JsonObject(),
    };

    private static IEnumerable<Func<Snapshot, string, JsonNode?, AdvanceResult>> Engines()
    {
        yield return GiftMachine.Built.Engine.Advance;
        yield return new IrMachine(
            JsonNode.Parse(IrExporter.Export(GiftMachine.Built)).NotNull().AsObject()
        ).Advance;
    }

    private static JsonObject Input(string address, string giftMessage) =>
        new() { ["address"] = address, ["giftMessage"] = giftMessage };

    [TestCaseSource(nameof(Engines))]
    public void A_move_whose_conditions_all_hold_is_taken(
        Func<Snapshot, string, JsonNode?, AdvanceResult> advance
    ) =>
        advance(Cart, "SetAddress", Input("1 Main St", "Hi Ada"))
            .Should()
            .BeOfType<AdvanceResult.Transitioned>()
            .Which.Snapshot.State.Should()
            .Be("Address");

    [TestCaseSource(nameof(Engines))]
    public void A_failing_guard_says_the_guards_message(
        Func<Snapshot, string, JsonNode?, AdvanceResult> advance
    ) =>
        advance(Cart, "SetAddress", Input("", "Happy birthday, Ada"))
            .Should()
            .Be(new AdvanceResult.Rejected(RefusalCode.GuardFailed, GiftMachine.NoAddress));

    [TestCaseSource(nameof(Engines))]
    public void A_failing_check_says_its_own_message_though_the_guard_held(
        Func<Snapshot, string, JsonNode?, AdvanceResult> advance
    ) =>
        advance(Cart, "SetAddress", Input("1 Main St", "Happy birthday, Ada"))
            .Should()
            .Be(new AdvanceResult.Rejected(RefusalCode.GuardFailed, GiftMachine.LongMessage));

    [Test]
    public void The_IR_carries_the_check_after_the_guard()
    {
        var edge = JsonNode
            .Parse(IrExporter.Export(GiftMachine.Built))
            .NotNull()["transitions"]
            .NotNull()[0]
            .NotNull();
        var checks = edge["checks"].NotNull().AsArray();

        edge["guardMessage"].NotNull().GetValue<string>().Should().Be(GiftMachine.NoAddress);
        checks.Should().ContainSingle();
        checks[0]
            .NotNull()["message"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be(GiftMachine.LongMessage);
    }

    [Test]
    public void A_condition_after_the_first_with_no_message_of_its_own_is_refused()
    {
        var m = new MachineBuilder<GiftState, GiftTrigger>();
        m.Id("gift").Version(1).StartsAt(GiftState.Cart, () => new JsonObject());

        var act = () =>
            m.In(GiftState.Cart)
                .On(GiftTrigger.SetAddress)
                .When((_, _) => true)
                .Because("First.")
                .When((_, _) => true)
                .To(GiftState.Address);

        act.Should().Throw<InvalidOperationException>().WithMessage("*needs a Because*");
    }

    [Test]
    public void A_second_When_before_any_Because_still_replaces_the_first()
    {
        var m = new MachineBuilder<GiftState, GiftTrigger>();
        m.Id("gift").Version(1).StartsAt(GiftState.Cart, () => new JsonObject());
        m.In(GiftState.Cart)
            .On(GiftTrigger.SetAddress)
            .When((_, _) => false)
            .When((_, _) => true)
            .Because("Never shown.")
            .To(GiftState.Address);

        var built = m.Build();

        built.Definition.Transitions[0].Checks.Should().BeEmpty();
        built.Engine.Advance(Cart, "SetAddress").Should().BeOfType<AdvanceResult.Transitioned>();
    }
}
