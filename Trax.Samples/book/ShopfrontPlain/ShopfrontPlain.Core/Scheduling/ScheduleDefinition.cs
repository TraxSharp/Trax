using System.Globalization;

namespace ShopfrontPlain.Scheduling;

// A schedule as the code declares it: daily at an hour (UTC), every so often, or after each
// success of a parent. Every time is UTC.
public sealed record ScheduleDefinition(string Name, string RunName, object Input)
{
    // Past its time by more than this, a run counts as missed.
    private static readonly TimeSpan MisfireThreshold = TimeSpan.FromMinutes(1);

    public int? DailyAtHour { get; init; }
    public TimeSpan? Every { get; init; }
    public string? Parent { get; init; }
    public int MaxRetries { get; init; } = 3;
    public IReadOnlyList<DateOnly> ExcludedDates { get; init; } = [];

    // A missed run is dropped rather than run late.
    public bool SkipMissed { get; init; }

    // Each run starts up to this much later, at random.
    public TimeSpan Variance { get; init; }

    public string? Cron =>
        DailyAtHour is { } hour ? $"0 {hour.ToString(CultureInfo.InvariantCulture)} * * *" : null;

    // The latest occurrence at or before now that is not yet dealt with, or null. A daily schedule
    // first runs at its next hour after it was created; an interval at once.
    public DateTime? DueOccurrence(Schedule stored, DateTime? parentSucceededAt, DateTime now)
    {
        if (DailyAtHour is { } hour)
        {
            var today = now.Date.AddHours(hour);
            var latest = today <= now ? today : today.AddDays(-1);
            return
                latest > (stored.LastOccurrenceAt ?? stored.CreatedAt)
                && now >= latest + Offset(latest)
                ? latest
                : null;
        }
        if (Every is { } every)
            return stored.LastOccurrenceAt is not { } last || now >= last + every ? now : null;
        return
            parentSucceededAt is { } succeeded && succeeded > (stored.LastOccurrenceAt ?? default)
            ? succeeded
            : null;
    }

    // Whether this occurrence is dealt with by not running it: an excluded date, or missed.
    public bool Skips(DateTime occurrence, DateTime now) =>
        ExcludedDates.Contains(DateOnly.FromDateTime(occurrence))
        || (SkipMissed && now > occurrence + Offset(occurrence) + MisfireThreshold);

    // The same random delay for an occurrence on every pass, and on every hub.
    private TimeSpan Offset(DateTime occurrence) =>
        Variance <= TimeSpan.Zero
            ? TimeSpan.Zero
            : TimeSpan.FromTicks(
                (long)(
                    new Random((int)(occurrence.Ticks % int.MaxValue)).NextDouble() * Variance.Ticks
                )
            );
}
