namespace ShopfrontPlain.Scheduling;

public sealed record ScheduleRow(
    string Name,
    string RunName,
    string? Cron,
    TimeSpan? Every,
    string? Parent,
    int MaxRetries,
    DateTime? LastOccurrenceAt
);
