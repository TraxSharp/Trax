namespace ShopfrontRecordings;

// The checkouts the website's fraud section plays: three customers' first orders, one above the
// live rule's line (100), one between the candidate's (60) and the live rule's, and one below
// both. Each customer is new, so each order is a first order. The held order comes first, so it
// reserves nothing the others need.
internal static class FraudScenarios
{
    public static readonly IReadOnlyList<CheckoutScenario> All =
    [
        new(
            "first-order-120",
            "A first order of $120",
            "A new customer's first order is $120. The live rule holds first orders of $100 or more, so the order is refused before anything is reserved or charged.",
            [new("MUG", 10)],
            CheckoutScenarios.Card,
            Presses: 1,
            End: "Failed",
            Held: true
        ),
        new(
            "first-order-74",
            "A first order of $74",
            "A new customer's first order is $74. The live rule lets it through. The stricter candidate rule, asked beside it, would have held it: the disagreement is recorded, and the order goes ahead.",
            [new("TEE", 2), new("MUG", 2)],
            CheckoutScenarios.Card,
            Presses: 1,
            End: "Placed"
        ),
        new(
            "first-order-24",
            "A first order of $24",
            "A new customer's first order is $24. Both rules let it through, and they agree.",
            [new("MUG", 2)],
            CheckoutScenarios.Card,
            Presses: 1,
            End: "Placed"
        ),
    ];
}
