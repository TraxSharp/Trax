using System.Text.Json.Nodes;
using Trax.Core.Extensions;
using Trax.Effect.Services.ServiceTrain;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.Fakes;

/// <summary>
/// One checkout written twice: <see cref="Long"/> with the builder's long forms (a context on every state, a set per
/// field, an input built by hand, every differential sample written out) and <see cref="Short"/> with the shorthand
/// (a default context, <c>SetFromInput</c>, <c>AbsentOr().LengthAtMost</c>, <c>Invokes&lt;TTrain&gt;().Takes</c>,
/// <c>SamplesFromRules</c>). Both must export the same IR.
/// </summary>
public static class BasketMachines
{
    public const string NoAddress = "Give an address to send it to.";
    public const string LongGift = "A gift message is at most 20 characters.";

    public sealed record Line
    {
        public string Sku { get; init; } = "";
        public int Quantity { get; init; }
    }

    public sealed record PlacedLine
    {
        public string Sku { get; init; } = "";
        public int Quantity { get; init; }
    }

    public sealed record CartContext
    {
        public IReadOnlyList<Line> Lines { get; init; } = [];
        public string Address { get; init; } = "";
        public string? GiftMessage { get; init; }
    }

    public sealed record PlacedContext
    {
        public IReadOnlyList<Line> Lines { get; init; } = [];
        public string Address { get; init; } = "";
        public string? GiftMessage { get; init; }
        public string OrderId { get; init; } = "";
    }

    public sealed record LinesInput
    {
        public IReadOnlyList<Line> Lines { get; init; } = [];
    }

    public sealed record AddressInput
    {
        public string Address { get; init; } = "";
        public string? GiftMessage { get; init; }
    }

    public sealed record PlaceInput
    {
        public IReadOnlyList<PlacedLine> Lines { get; init; } = [];
        public string Address { get; init; } = "";
    }

    public sealed record PlaceOutput
    {
        public string OrderId { get; init; } = "";
    }

    public interface IPlaceBasketTrain : IServiceTrain<PlaceInput, PlaceOutput>;

    private static JsonObject Initial() =>
        new()
        {
            ["lines"] = new JsonArray(),
            ["address"] = "",
            ["giftMessage"] = null,
        };

    public static BuiltMachine<BasketState, BasketTrigger> Long()
    {
        var m = new MachineBuilder<BasketState, BasketTrigger>();
        m.Id("basket").Version(1).StartsAt(BasketState.Cart, Initial);

        m.In(BasketState.Cart)
            .Context<CartContext>()
            .On(BasketTrigger.SetLines)
            .WithInput<LinesInput>()
            .Reduce(Set((CartContext c) => c.Lines).FromInput((LinesInput i) => i.Lines))
            .To(BasketState.Cart)
            .On(BasketTrigger.SetAddress)
            .WithInput<AddressInput>()
            .When(Input((AddressInput i) => i.Address).NonEmpty())
            .Because(NoAddress)
            .When(
                Any(
                    Input((AddressInput i) => i.GiftMessage).Absent(),
                    new Rule.Length(RuleSource.Input, "giftMessage", CompareOp.LessOrEqual, 20)
                )
            )
            .Because(LongGift)
            .Reduce(
                SetAll(
                    Set((CartContext c) => c.Address).FromInput((AddressInput i) => i.Address),
                    Set((CartContext c) => c.GiftMessage)
                        .FromInput((AddressInput i) => i.GiftMessage)
                )
            )
            .To(BasketState.Address);
        m.In(BasketState.Address)
            .Context<CartContext>()
            .On(BasketTrigger.Place)
            .To(BasketState.Placing);
        m.In(BasketState.Placing)
            .Context<CartContext>()
            .Invokes<IPlaceBasketTrain, PlaceInput, PlaceOutput>(PlaceInputFor)
            .OnDone(
                BasketState.Placed,
                reduce: Set((PlacedContext c) => c.OrderId).FromInput((PlaceOutput o) => o.OrderId)
            )
            .OnFailed(BasketState.Failed)
            .OnCancelled(BasketState.Failed);
        m.In(BasketState.Failed)
            .Context<CartContext>()
            .On(BasketTrigger.Retry)
            .To(BasketState.Placing);
        m.In(BasketState.Placed).Context<PlacedContext>();
        HandWrittenSamples(m);
        return m.Build();
    }

    // The samples SamplesFromRules derives, written out: a field's plain value, then each boundary of its rules.
    private static void HandWrittenSamples(MachineBuilder<BasketState, BasketTrigger> m) =>
        m.Differential(d =>
            d.Sample(BasketTrigger.SetLines, new LinesInput())
                .Sample(
                    BasketTrigger.SetAddress,
                    new AddressInput { Address = "a", GiftMessage = "a" }
                )
                .Sample(
                    BasketTrigger.SetAddress,
                    new AddressInput { Address = "", GiftMessage = "a" }
                )
                .Sample(BasketTrigger.SetAddress, new AddressInput { Address = "a" })
                .Sample(BasketTrigger.SetAddress, Gift(19))
                .Sample(BasketTrigger.SetAddress, Gift(20))
                .Sample(BasketTrigger.SetAddress, Gift(21))
                .OutcomeSample(BasketState.Placing, new PlaceOutput { OrderId = "o-1" })
        );

    public static BuiltMachine<BasketState, BasketTrigger> Short()
    {
        var m = new MachineBuilder<BasketState, BasketTrigger>();
        m.Id("basket").Version(1).StartsAt(BasketState.Cart, Initial).Context<CartContext>();

        m.In(BasketState.Cart)
            .On(BasketTrigger.SetLines)
            .WithInput<LinesInput>()
            .Reduce(SetFromInput((CartContext c) => c.Lines))
            .To(BasketState.Cart)
            .On(BasketTrigger.SetAddress)
            .WithInput<AddressInput>()
            .When(Input((AddressInput i) => i.Address).NonEmpty())
            .Because(NoAddress)
            .When(Input((AddressInput i) => i.GiftMessage).AbsentOr().LengthAtMost(20))
            .Because(LongGift)
            .Reduce(SetFromInput((CartContext c) => c.Address, c => c.GiftMessage))
            .To(BasketState.Address);
        m.In(BasketState.Address).On(BasketTrigger.Place).To(BasketState.Placing);
        m.In(BasketState.Placing)
            .Invokes<IPlaceBasketTrain>()
            .Takes((CartContext c) => c.Lines, c => c.Address)
            .OnDone(BasketState.Placed, reduce: SetFromInput((PlacedContext c) => c.OrderId))
            .OnFailed(BasketState.Failed)
            .OnCancelled(BasketState.Failed);
        m.In(BasketState.Failed).On(BasketTrigger.Retry).To(BasketState.Placing);
        m.In(BasketState.Placed).Context<PlacedContext>();

        m.Differential(d =>
            d.SamplesFromRules()
                .OutcomeSample(BasketState.Placing, new PlaceOutput { OrderId = "o-1" })
        );
        return m.Build();
    }

    private static AddressInput Gift(int length) =>
        new() { Address = "a", GiftMessage = new string('a', length) };

    // The input the long form builds by hand, field by field.
    private static PlaceInput PlaceInputFor(JsonObject cart) =>
        new()
        {
            Lines =
            [
                .. cart["lines"]
                    .NotNull()
                    .AsArray()
                    .Select(line => new PlacedLine
                    {
                        Sku = line.NotNull()["sku"].NotNull().GetValue<string>(),
                        Quantity = line["quantity"].NotNull().GetValue<int>(),
                    }),
            ],
            Address = cart["address"].NotNull().GetValue<string>(),
        };
}
