namespace ShopfrontPlain.Scheduling;

public sealed record DeadLetterRow(
    long Id,
    string ScheduleName,
    string Status,
    string Reason,
    string? Note,
    DateTime CreatedAt,
    DateTime? ResolvedAt
)
{
    public static DeadLetterRow From(DeadLetter d) =>
        new(d.Id, d.ScheduleName, d.Status.ToString(), d.Reason, d.Note, d.CreatedAt, d.ResolvedAt);
}
