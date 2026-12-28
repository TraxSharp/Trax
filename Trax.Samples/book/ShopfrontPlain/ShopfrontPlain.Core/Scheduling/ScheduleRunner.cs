using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Staff;

namespace ShopfrontPlain.Scheduling;

// The hub's scheduler. Each pass queues what is due for the worker, retries a failed run after its
// backoff, and sets a schedule aside as a dead letter once it has failed more than it may retry.
// One hub at a time does it, under an advisory lock.
public sealed class ScheduleRunner(
    IServiceScopeFactory scopes,
    IReadOnlyList<ScheduleDefinition> definitions,
    RunTimings timings,
    IStaffNotifier staff,
    TimeProvider clock,
    ILogger<ScheduleRunner> logger
) : IJobRunner
{
    // Failures further back than this never add up to a dead letter.
    private static readonly TimeSpan FailureWindow = TimeSpan.FromHours(24);

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await db
                    .Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7201413)", ct)
                    .ConfigureAwait(false);
                var now = clock.GetUtcNow().UtcDateTime;
                var stored = await db
                    .Schedules.ToDictionaryAsync(s => s.Name, StringComparer.Ordinal, ct)
                    .ConfigureAwait(false);
                var told = new List<string>();
                foreach (var definition in definitions)
                    if (
                        await Pass(db, definition, stored[definition.Name], now, ct)
                            .ConfigureAwait(false) is
                        { } message
                    )
                        told.Add(message);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);

                foreach (var message in told)
                    await staff.Notify(message, ct).ConfigureAwait(false);
            }
            return false;
        }
    }

    // Writes the declared schedules: a new one is created, one that exists is updated.
    public static async Task Sync(
        ShopDbContext db,
        IReadOnlyList<ScheduleDefinition> definitions,
        DateTime now,
        CancellationToken ct
    )
    {
        var stored = await db
            .Schedules.ToDictionaryAsync(s => s.Name, StringComparer.Ordinal, ct)
            .ConfigureAwait(false);
        foreach (var definition in definitions)
        {
            if (!stored.TryGetValue(definition.Name, out var schedule))
            {
                schedule = new Schedule
                {
                    Name = definition.Name,
                    RunName = definition.RunName,
                    Input = "{}",
                    CreatedAt = now,
                };
                db.Schedules.Add(schedule);
            }
            schedule.RunName = definition.RunName;
            schedule.Input = JsonSerializer.Serialize(definition.Input, RunJson.Options);
            schedule.Cron = definition.Cron;
            schedule.Every = definition.Every;
            schedule.Parent = definition.Parent;
            schedule.MaxRetries = definition.MaxRetries;
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    // Queues a run of the schedule now, as its time, a retry or staff do. The caller saves it.
    public static Run Queue(ShopDbContext db, Schedule schedule, DateTime now)
    {
        var run = Run.Queued(schedule.RunName, customerId: null, new { }, now);
        run.Input = schedule.Input;
        run.ScheduleName = schedule.Name;
        db.Runs.Add(run);
        return run;
    }

    // What to tell staff, when the schedule was set aside.
    private async Task<string?> Pass(
        ShopDbContext db,
        ScheduleDefinition definition,
        Schedule schedule,
        DateTime now,
        CancellationToken ct
    )
    {
        var name = definition.Name;
        if (
            await db
                .DeadLetters.AnyAsync(
                    d =>
                        d.ScheduleName == name && d.Status == DeadLetterStatus.AwaitingIntervention,
                    ct
                )
                .ConfigureAwait(false)
        )
            return null;

        var runs = db.Runs.Where(r => r.ScheduleName == name);
        if (
            await runs.AnyAsync(r => r.State == RunState.Queued || r.State == RunState.Running, ct)
                .ConfigureAwait(false)
        )
            return null;

        var latest = await runs.OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        if (latest is { State: RunState.Failed })
        {
            var (handled, message) = await AfterFailure(db, definition, schedule, latest, now, ct)
                .ConfigureAwait(false);
            if (handled)
                return message;
        }

        var parentSucceededAt = definition.Parent is { } parent
            ? await db
                .Runs.Where(r => r.ScheduleName == parent && r.State == RunState.Completed)
                .MaxAsync(r => r.EndedAt, ct)
                .ConfigureAwait(false)
            : null;
        if (definition.DueOccurrence(schedule, parentSucceededAt, now) is not { } occurrence)
            return null;
        schedule.LastOccurrenceAt = occurrence;
        if (!definition.Skips(occurrence, now))
            Queue(db, schedule, now);
        return null;
    }

    // A schedule whose latest run failed: retried after its backoff, or set aside once it failed
    // more than it may retry. Not handled when its failures are outside the window, so it runs on
    // its times again.
    private async Task<(bool Handled, string? Message)> AfterFailure(
        ShopDbContext db,
        ScheduleDefinition definition,
        Schedule schedule,
        Run latest,
        DateTime now,
        CancellationToken ct
    )
    {
        var name = definition.Name;
        var resolved = await db
            .DeadLetters.Where(d => d.ScheduleName == name && d.ResolvedAt != null)
            .MaxAsync(d => d.ResolvedAt, ct)
            .ConfigureAwait(false);
        var since = now - FailureWindow;
        if (resolved > since)
            since = resolved.Value;
        var failures = await db
            .Runs.CountAsync(
                r => r.ScheduleName == name && r.State == RunState.Failed && r.CreatedAt > since,
                ct
            )
            .ConfigureAwait(false);
        if (failures == 0)
            return (false, null);

        if (failures > definition.MaxRetries)
        {
            var reason = string.Create(
                CultureInfo.InvariantCulture,
                $"Max retries exceeded: ({failures}) failures > ({definition.MaxRetries}) max retries"
            );
            db.DeadLetters.Add(
                new DeadLetter
                {
                    ScheduleName = name,
                    Reason = reason,
                    Status = DeadLetterStatus.AwaitingIntervention,
                    CreatedAt = now,
                }
            );
            logger.LogWarning("Schedule {Schedule} is a dead letter: {Reason}", name, reason);
            return (true, $"{name} stopped: {reason}.");
        }

        // A retry picks up after the failed run's checkpoint, when it stored one.
        if (now >= latest.EndedAt + timings.RetryDelayAfter(failures))
        {
            var retry = Queue(db, schedule, now);
            retry.Checkpoint = latest.Checkpoint;
            retry.ResumedFrom = latest.Checkpoint is null ? null : latest.Id;
        }
        return (true, null);
    }
}
