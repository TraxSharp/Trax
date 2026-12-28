using System.ComponentModel.DataAnnotations;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Checkouts;

// A customer's checkout, and what it has gathered so far.
public sealed class Checkout
{
    public Guid Id { get; set; }
    public required string CustomerId { get; set; }
    public CheckoutState State { get; set; }
    public IReadOnlyList<OrderLine>? Lines { get; set; }
    public string? Address { get; set; }
    public string? PaymentToken { get; set; }
    public Guid? OrderId { get; set; }

    // The run Placing queued. Only its outcome moves the checkout on.
    public Guid? InvokedRunId { get; set; }

    // The parcel Shipping started. Only its delivery moves the checkout on.
    public Guid? ParcelId { get; set; }

    // When a cart left alone is abandoned; null outside Cart.
    public DateTime? DueAt { get; set; }

    // Bumped on every move and checked on save, so two racing moves cannot both land.
    [ConcurrencyCheck]
    public int Revision { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
