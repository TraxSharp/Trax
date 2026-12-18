using System.Text.Json.Nodes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.Fakes;

/// <summary>
/// A move with a guard and one check after it: <c>SetAddress</c> needs an address (the guard, "Give an address.") and a
/// gift message of at most 10 characters (the check, with its own message). Its exported IR is the committed
/// <c>machines/gift/gift.ir.json</c>, so the kit pins that every engine refuses the move when only the check fails.
/// </summary>
public static class GiftMachine
{
    public const string NoAddress = "Give an address.";
    public const string LongMessage = "A gift message is at most 10 characters.";

    public sealed record AddressInput
    {
        public string Address { get; init; } = "";
        public string GiftMessage { get; init; } = "";
    }

    public static readonly BuiltMachine<GiftState, GiftTrigger> Built = Build();

    private static BuiltMachine<GiftState, GiftTrigger> Build()
    {
        var m = new MachineBuilder<GiftState, GiftTrigger>();
        m.Id("gift").Version(1).StartsAt(GiftState.Cart, () => new JsonObject());

        m.In(GiftState.Cart)
            .Context()
            .On(GiftTrigger.SetAddress)
            .WithInput<AddressInput>()
            .When(Input((AddressInput i) => i.Address).NonEmpty())
            .Because(NoAddress)
            .When(new Rule.Length(RuleSource.Input, "giftMessage", CompareOp.LessOrEqual, 10))
            .Because(LongMessage)
            .To(GiftState.Address);

        m.In(GiftState.Address).Context();

        return m.Build();
    }
}
