using System.Text.Json.Nodes;
using Shopfront.Auth;
using Shopfront.Machines.Checkout.Models;
using Shopfront.Machines.Parcel;
using Shopfront.Machines.Parcel.Models;
using Shopfront.Trains.PlaceOrder;
using Trax.Effect.Attributes;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;
using static Trax.StateMachine.Rules;

namespace Shopfront.Machines.Checkout;

[TraxMachine]
public sealed class CheckoutMachine : Machine<CheckoutState, CheckoutTrigger>
{
    private static readonly Rule HasLines = Field((CheckoutContext c) => c.Lines).CountAtLeast(1);

    protected override void Configure(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.Id("checkout")
            .Version(1)
            .StartsAt(CheckoutState.Cart, () => new JsonObject())
            .Context<CheckoutContext>()
            .Start<CheckoutStart>(start => start.Reduce(Keep()).Requires(Roles.Customer))
            .Get(read => read.OwnerOnly())
            .Watch(read => read.OwnerOnly())
            .Discard(read => read.OwnerOnly());

        ShoppingStates(m);
        OrderStates(m);
        DifferentialSamples(m);
    }

    // Filling the cart, giving the address and choosing how to pay.
    private static void ShoppingStates(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.In(CheckoutState.Cart)
            .After(TimeSpan.FromHours(2))
            .GoTo(CheckoutState.Abandoned)
            .On(CheckoutTrigger.SetLines)
            .AnyAuthenticated()
            .WithInput<LinesInput>()
            .Reduce(SetFromInput((CheckoutContext c) => c.Lines))
            .To(CheckoutState.Cart)
            .On(CheckoutTrigger.SetAddress)
            .AnyAuthenticated()
            .WithInput<AddressInput>()
            .When(All(HasLines, Input((AddressInput i) => i.Address).NonEmpty()))
            .Because("Put something in the cart and give an address to send it to.")
            .Reduce(SetFromInput((CheckoutContext c) => c.Address))
            .To(CheckoutState.Address);

        m.In(CheckoutState.Address)
            .On(CheckoutTrigger.Back)
            .AnyAuthenticated()
            .To(CheckoutState.Cart)
            .On(CheckoutTrigger.ChoosePayment)
            .AnyAuthenticated()
            .WithInput<PaymentInput>()
            .When(Input((PaymentInput i) => i.PaymentToken).NonEmpty())
            .Because("Choose how to pay.")
            .Reduce(SetFromInput((CheckoutContext c) => c.PaymentToken))
            .To(CheckoutState.Payment);

        m.In(CheckoutState.Payment)
            .On(CheckoutTrigger.Back)
            .AnyAuthenticated()
            .To(CheckoutState.Address)
            .On(CheckoutTrigger.PlaceOrder)
            .Requires(Roles.Customer)
            .To(CheckoutState.Placing);
    }

    // Placing the order and what follows it, and the cart left too long.
    private static void OrderStates(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        // Entering Placing runs PlaceOrder with what the checkout gathered, and its end moves the checkout.
        m.In(CheckoutState.Placing)
            .Context<PlacingContext>()
            .Invokes<IPlaceOrderTrain>()
            .Takes((PlacingContext c) => c.Lines, c => c.PaymentToken)
            .OnDone(CheckoutState.Placed, reduce: SetFromInput((PlacedContext c) => c.OrderId))
            .OnFailed(CheckoutState.Failed)
            .OnCancelled(CheckoutState.Failed);

        m.In(CheckoutState.Failed)
            .On(CheckoutTrigger.Retry)
            .Requires(Roles.Customer)
            .To(CheckoutState.Placing);

        m.In(CheckoutState.Placed)
            .Context<PlacedContext>()
            .On(CheckoutTrigger.Track)
            .AnyAuthenticated()
            .To(CheckoutState.Shipping);

        // Entering Shipping starts the parcel's machine, and its end moves the checkout.
        m.In(CheckoutState.Shipping)
            .Context<ShippingContext>()
            .Spawns<ParcelMachine, ShippingContext, ParcelResult>(c => c.ParcelId)
            .OnDone(CheckoutState.Delivered)
            .OnFailed(CheckoutState.Placed)
            .OnCancelled(CheckoutState.Placed);

        m.In(CheckoutState.Delivered).Context<ShippingContext>();

        m.In(CheckoutState.Abandoned)
            .On(CheckoutTrigger.StartOver)
            .AnyAuthenticated()
            .Reduce(Reset())
            .To(CheckoutState.Cart);
    }

    // The inputs and outcomes the differential corpus is generated from.
    private static void DifferentialSamples(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.Differential(d =>
            // A cart with something in it, which the derived samples do not give, and a
            // payment with no token at all; SamplesFromRules adds the rest.
            d.Sample(
                    CheckoutTrigger.SetLines,
                    new LinesInput { Lines = [new CartLine { Sku = "MUG", Quantity = 2 }] }
                )
                .EmptySample(CheckoutTrigger.ChoosePayment)
                .SamplesFromRules()
                .OutcomeSample(
                    CheckoutState.Placing,
                    new PlaceOrderOutput(
                        // 3179f9c4-07ba-4f64-ac64-e7026995cc89
                        new Guid(
                            0x3179f9c4,
                            0x07ba,
                            0x4f64,
                            0xac,
                            0x64,
                            0xe7,
                            0x02,
                            0x69,
                            0x95,
                            0xcc,
                            0x89
                        ),
                        24.00m,
                        "tx_sample"
                    )
                )
        );
    }
}
