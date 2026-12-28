using Trax.Effect.Models.Manifest;

namespace Shopfront.Trains.RefundReturn;

// The return the check accepted, with what was paid for the order. The refund runs on the worker
// with nobody signed in, and the shop shows an order only to its customer, so the order is read
// before the refund is scheduled, while the customer is still the caller. A retry is linked to the
// run it repeats only when its input is the same, so nothing that changes between attempts goes in
// here.
public record RefundReturnInput : IManifestProperties
{
    public required string OrderId { get; init; }
    public required string CustomerId { get; init; }
    public required string Reason { get; init; }
    public required decimal Paid { get; init; }
    public required string TransactionId { get; init; }
}
