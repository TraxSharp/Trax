using Shopfront.Payments;

namespace ShopfrontRecordings;

// The checkouts the website plays. Every fault is the shop's own: the fake payment provider's
// declining token, and the catalogue's caps, of which the shop has none. The recorder keeps them
// at none (Shop.KeepTheSupplierDown), and the out-of-stock recording says so.
//
// A cart left alone is not recorded: the checkout abandons it after two hours, a timer the
// machine fixes and no setting shortens, and timers are armed and found due on the database's
// clock, which the recorder cannot move.
internal static class CheckoutScenarios
{
    public const string Card = "tok_visa";

    public static readonly IReadOnlyList<CheckoutScenario> All =
    [
        new(
            "order",
            "Buy two mugs",
            "She puts two mugs in the cart on her laptop, pays, and places the order. Her phone follows every step.",
            [new("MUG", 2)],
            Card,
            Presses: 1,
            End: "Placed"
        ),
        new(
            "declined",
            "The card is declined",
            "The bank declines her card, so the order fails, the mug goes back on the shelf and nothing is charged.",
            [new("MUG", 1)],
            FakePaymentProvider.DeclinedToken,
            Presses: 1,
            End: "Failed"
        ),
        new(
            "out-of-stock",
            "Out of stock",
            "The cap in her cart has sold out, so the order stops before her card is touched.",
            [new("MUG", 1), new("CAP", 1)],
            Card,
            Presses: 1,
            End: "Failed",
            Injected: "The shop restocks anything running low from its supplier every minute. The recorder kept the supplier down, as the shop's own development switch does, so the caps stayed sold out. Everything else ran as the shop runs."
        ),
        new(
            "pressed-twice",
            "Place order pressed twice",
            "She presses Place order twice. The second press gets the first one's answer: one order, one payment.",
            [new("TEE", 1)],
            Card,
            Presses: 2,
            End: "Placed"
        ),
    ];
}
