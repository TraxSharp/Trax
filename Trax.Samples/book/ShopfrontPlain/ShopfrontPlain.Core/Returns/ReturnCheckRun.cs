namespace ShopfrontPlain.Returns;

// What happened when the worker ran a job: how it ended, and the error if it failed.
public sealed class ReturnCheckRun
{
    public long Id { get; set; }
    public long JobId { get; set; }
    public Guid ReturnId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? Outcome { get; set; }
    public string? Error { get; set; }
}
