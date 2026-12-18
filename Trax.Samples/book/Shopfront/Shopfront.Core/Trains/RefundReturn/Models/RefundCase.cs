namespace Shopfront.Trains.RefundReturn.Models;

// What the questions are asked about. A retry replays an answer only when this hashes the same,
// so it holds nothing that changes between attempts: no clock, no counter.
public sealed record RefundCase(
    Guid OrderId,
    string CustomerId,
    string Reason,
    decimal Paid,
    string TransactionId
);
