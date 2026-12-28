using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Scheduling;

// The schedules and their dead letters, for staff.
public static class SchedulingEndpoints
{
    public static IEndpointRouteBuilder MapScheduling(this IEndpointRouteBuilder app)
    {
        var schedules = app.MapGroup("/api/schedules").StaffOnly();
        schedules.MapGet("/", ListSchedules);
        schedules.MapPost("/{name}/run", RunNow);

        var deadLetters = app.MapGroup("/api/dead-letters").StaffOnly();
        deadLetters.MapGet("/", ListDeadLetters);
        deadLetters.MapPost("/{id:long}/requeue", Requeue);
        deadLetters.MapPost("/{id:long}/acknowledge", Acknowledge);
        return app;
    }

    private static async Task<IResult> ListSchedules(ShopDbContext db, CancellationToken ct) =>
        Results.Ok(
            await db
                .Schedules.AsNoTracking()
                .OrderBy(s => s.Name)
                .Select(s => new ScheduleRow(
                    s.Name,
                    s.RunName,
                    s.Cron,
                    s.Every,
                    s.Parent,
                    s.MaxRetries,
                    s.LastOccurrenceAt
                ))
                .ToListAsync(ct)
                .ConfigureAwait(false)
        );

    // Runs the schedule now, outside its times.
    private static async Task<IResult> RunNow(
        string name,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var schedule = await db
            .Schedules.SingleOrDefaultAsync(s => s.Name == name, ct)
            .ConfigureAwait(false);
        if (schedule is null)
            return Problems.Refused("NOT_FOUND", $"No schedule named '{name}'.");
        var run = ScheduleRunner.Queue(db, schedule, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(
            new Outcome(Success: true, $"Schedule '{name}' triggered: queued a new run.", run.Id)
        );
    }

    private static async Task<IResult> ListDeadLetters(ShopDbContext db, CancellationToken ct)
    {
        var deadLetters = await db
            .DeadLetters.AsNoTracking()
            .OrderByDescending(d => d.Id)
            .Take(50)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Results.Ok(deadLetters.Select(DeadLetterRow.From));
    }

    // Runs the schedule again at once, with no backoff, and puts it back on its times. Its
    // failures so far no longer count.
    private static Task<IResult> Requeue(
        long id,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) =>
        Resolve(
            id,
            db,
            clock,
            DeadLetterStatus.Requeued,
            note: null,
            run: true,
            "Dead letter requeued",
            ct
        );

    // Puts the schedule back on its times without running it.
    private static Task<IResult> Acknowledge(
        long id,
        AcknowledgeInput? input,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) =>
        Resolve(
            id,
            db,
            clock,
            DeadLetterStatus.Acknowledged,
            input?.Note,
            run: false,
            "Dead letter acknowledged",
            ct
        );

    private static async Task<IResult> Resolve(
        long id,
        ShopDbContext db,
        TimeProvider clock,
        DeadLetterStatus status,
        string? note,
        bool run,
        string message,
        CancellationToken ct
    )
    {
        var deadLetter = await db
            .DeadLetters.SingleOrDefaultAsync(d => d.Id == id, ct)
            .ConfigureAwait(false);
        if (deadLetter is null)
            return Problems.Refused("NOT_FOUND", "No dead letter with that id.");
        if (deadLetter.Status != DeadLetterStatus.AwaitingIntervention)
            return Problems.Refused("ALREADY_RESOLVED", "The dead letter is already resolved.");

        var now = clock.GetUtcNow().UtcDateTime;
        deadLetter.Status = status;
        deadLetter.Note = note;
        deadLetter.ResolvedAt = now;
        Guid? runId = null;
        if (run)
        {
            var schedule = await db
                .Schedules.SingleAsync(s => s.Name == deadLetter.ScheduleName, ct)
                .ConfigureAwait(false);
            runId = ScheduleRunner.Queue(db, schedule, now).Id;
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new Outcome(Success: true, message, runId));
    }
}
