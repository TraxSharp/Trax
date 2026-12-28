using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Checkouts;

// What the checkout has gathered so far.
public sealed record CheckoutContextDto(
    IReadOnlyList<OrderLine>? Lines,
    string? Address,
    string? PaymentToken,
    Guid? OrderId,
    Guid? ParcelId
);
