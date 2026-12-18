namespace Shopfront.Trains.RefundReturn.Models;

// What happened to the refund. Both tracks of the gate end in one, and the checkpoint keeps it. A
// retry that starts from the checkpoint has this and nothing else, so it carries the customer the
// email goes to.
public sealed record RefundOutcome(
    Guid OrderId,
    string CustomerId,
    decimal Amount,
    bool Refunded,
    string? RefundId
);
