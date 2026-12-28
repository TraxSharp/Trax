namespace ShopfrontPlain.Returns;

// A check the hub queued for the worker when a return was sent.
public sealed class ReturnCheckJob
{
    public long Id { get; set; }
    public Guid ReturnId { get; set; }
    public required string CustomerId { get; set; }
    public string? OrderId { get; set; }
    public DateTime EnqueuedAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public string? ClaimedBy { get; set; }
    public DateTime? DoneAt { get; set; }
}
