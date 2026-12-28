namespace ShopfrontPlain.Scheduling;

// A schedule that failed more often than it may retry. It runs again only once staff requeue it
// or acknowledge it.
public sealed class DeadLetter
{
    public long Id { get; set; }
    public required string ScheduleName { get; set; }
    public required string Reason { get; set; }
    public DeadLetterStatus Status { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
}
