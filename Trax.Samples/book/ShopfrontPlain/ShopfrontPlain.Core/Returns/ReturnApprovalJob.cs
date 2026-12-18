namespace ShopfrontPlain.Returns;

// A return staff accepted, queued for the worker to schedule its refund. The row is the job and
// how it ended at once.
public sealed class ReturnApprovalJob
{
    public long Id { get; set; }
    public Guid ReturnId { get; set; }
    public required string CustomerId { get; set; }
    public string? OrderId { get; set; }
    public required string AcceptedBy { get; set; }
    public DateTime EnqueuedAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public string? ClaimedBy { get; set; }
    public DateTime? DoneAt { get; set; }
    public string? Outcome { get; set; }
    public string? Error { get; set; }
}
