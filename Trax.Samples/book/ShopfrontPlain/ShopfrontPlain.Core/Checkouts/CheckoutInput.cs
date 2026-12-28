using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Checkouts;

// What an event carries: SetLines the lines, SetAddress the address, ChoosePayment the token.
public sealed record CheckoutInput(
    IReadOnlyList<OrderLine>? Lines = null,
    string? Address = null,
    string? PaymentToken = null
);
