using ShopfrontPlain.Data;
using ShopfrontPlain.Parcels;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Runs;
using static ShopfrontPlain.Checkouts.CheckoutState;
using static ShopfrontPlain.Checkouts.CheckoutTrigger;

namespace ShopfrontPlain.Checkouts;

// A checkout's rules, shared by the hub's endpoints and the worker's runners.
public static class CheckoutRules
{
    public const string NeedsCartAndAddress =
        "Put something in the cart and give an address to send it to.";
    public const string NeedsPayment = "Choose how to pay.";

    // A cart left alone this long is abandoned. Every entry to Cart restarts the timer.
    public static readonly TimeSpan CartTimeout = TimeSpan.FromHours(2);

    public static IReadOnlyList<CheckoutTrigger> AvailableEvents(CheckoutState state) =>
        state switch
        {
            Cart => [SetLines, SetAddress],
            Address => [Back, ChoosePayment],
            CheckoutState.Payment => [Back, CheckoutTrigger.PlaceOrder],
            Failed => [Retry],
            Placed => [Track],
            Abandoned => [StartOver],
            _ => [],
        };

    // Only placing the order needs the customer role; the cart's own events need only its owner.
    public static bool CustomersOnly(CheckoutTrigger trigger) =>
        trigger is CheckoutTrigger.PlaceOrder or Retry;

    // The input field an event needs and was not given, or null.
    public static string? MissingInput(CheckoutTrigger trigger, CheckoutInput input) =>
        trigger switch
        {
            SetLines when input.Lines is null => "lines",
            SetAddress when input.Address is null => "address",
            ChoosePayment when input.PaymentToken is null => "paymentToken",
            _ => null,
        };

    // Why the event is refused, or null when its guard holds.
    public static string? Guard(Checkout checkout, CheckoutTrigger trigger, CheckoutInput input) =>
        trigger switch
        {
            SetAddress
                when checkout.Lines is not { Count: > 0 } || string.IsNullOrEmpty(input.Address) =>
                NeedsCartAndAddress,
            ChoosePayment when string.IsNullOrEmpty(input.PaymentToken) => NeedsPayment,
            _ => null,
        };

    public static Checkout Start(ShopDbContext db, string customerId, DateTime now)
    {
        var checkout = new Checkout
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            CreatedAt = now,
        };
        db.Checkouts.Add(checkout);
        Move(db, checkout, from: null, Cart, "Start", customerId, now);
        return checkout;
    }

    // Applies an event the state allows and whose guard holds. Entering Placing queues the run
    // that places the order, in the same save as the move.
    public static void Fire(
        ShopDbContext db,
        Checkout checkout,
        CheckoutTrigger trigger,
        CheckoutInput input,
        string actor,
        DateTime now
    )
    {
        var to = trigger switch
        {
            SetLines => Cart,
            SetAddress => Address,
            Back => checkout.State == CheckoutState.Payment ? Address : Cart,
            ChoosePayment => CheckoutState.Payment,
            CheckoutTrigger.PlaceOrder or Retry => Placing,
            StartOver => Cart,
            Track => Shipping,
            _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, message: null),
        };
        switch (trigger)
        {
            case SetLines:
                checkout.Lines = [.. input.Lines ?? []];
                break;
            case SetAddress:
                checkout.Address = input.Address;
                break;
            case ChoosePayment:
                checkout.PaymentToken = input.PaymentToken;
                break;
            case StartOver:
                checkout.Lines = null;
                checkout.Address = null;
                checkout.PaymentToken = null;
                break;
            case CheckoutTrigger.PlaceOrder or Retry:
                var run = Run.Queued(
                    PlaceOrderService.Name,
                    checkout.CustomerId,
                    new PlaceOrderInput(checkout.Lines ?? [], checkout.PaymentToken ?? ""),
                    now,
                    checkout.Id
                );
                db.Runs.Add(run);
                checkout.InvokedRunId = run.Id;
                break;
            case Track:
                var parcel = new Parcel
                {
                    Id = Guid.NewGuid(),
                    CheckoutId = checkout.Id,
                    State = ParcelState.Packed,
                    DueAt = now + Parcel.StepTime,
                };
                db.Parcels.Add(parcel);
                checkout.ParcelId = parcel.Id;
                break;
        }
        Move(db, checkout, checkout.State, to, trigger.ToString(), actor, now);
    }

    // The end of the run Placing queued: Placed with the order, or Failed. False, and nothing
    // changed, for a late result from a run the checkout has moved on from.
    public static bool Settle(
        ShopDbContext db,
        Checkout checkout,
        Guid runId,
        PlaceOrderOutput? output,
        DateTime now
    )
    {
        if (checkout.State != Placing || checkout.InvokedRunId != runId)
            return false;
        checkout.OrderId = output?.OrderId;
        var (to, move) = output is null ? (Failed, "Placing.failed") : (Placed, "Placing.done");
        Move(db, checkout, Placing, to, move, PlaceOrderService.Name, now);
        return true;
    }

    // The parcel Shipping started was delivered. False for any other parcel, or a checkout that
    // has moved on.
    public static bool Delivered(ShopDbContext db, Checkout checkout, Guid parcelId, DateTime now)
    {
        if (checkout.State != Shipping || checkout.ParcelId != parcelId)
            return false;
        Move(db, checkout, Shipping, CheckoutState.Delivered, "Shipping.done", "parcel", now);
        return true;
    }

    public static void Abandon(ShopDbContext db, Checkout checkout, DateTime now) =>
        Move(db, checkout, checkout.State, Abandoned, "After", "timer", now);

    // Moves the checkout and adds its history row. The caller saves both in one SaveChanges.
    private static void Move(
        ShopDbContext db,
        Checkout checkout,
        CheckoutState? from,
        CheckoutState to,
        string move,
        string actor,
        DateTime now
    )
    {
        db.CheckoutTransitions.Add(
            new CheckoutTransition
            {
                CheckoutId = checkout.Id,
                From = from,
                To = to,
                Move = move,
                Actor = actor,
                At = now,
            }
        );
        checkout.State = to;
        checkout.DueAt = to == Cart ? now + CartTimeout : null;
        checkout.Revision++;
        checkout.UpdatedAt = now;
    }
}
