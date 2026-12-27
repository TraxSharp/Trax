using Shopfront.Machines.Checkout.Models;

namespace Shopfront.Machines.Checkout;

// What a checkout holds while its order is placed: a cart and a way to pay, always.
public sealed record PlacingContext
{
    public IReadOnlyList<CartLine> Lines { get; init; } = [];
    public string? Address { get; init; }
    public string PaymentToken { get; init; } = "";
}
