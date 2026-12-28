using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Http;
using ShopfrontPlain.Scheduling;

namespace ShopfrontPlain.Runs;

// Every run, for staff: to find a failed one, and run it again from the top or from its checkpoint.
public static class RunOperationsEndpoints
{
    public static RouteGroupBuilder MapRunOperations(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/runs").StaffOnly();
        group.MapGet("/", List);
        group.MapPost("/{id:guid}/requeue", Requeue);
        group.MapPost("/{id:guid}/resume", Resume);
        return group;
    }

    private static async Task<IResult> List(
        string? name,
        RunState? state,
        ShopDbContext db,
        CancellationToken ct
    )
    {
        var runs = db.Runs.AsNoTracking();
        if (name is not null)
            runs = runs.Where(r => r.Name == name);
        if (state is not null)
            runs = runs.Where(r => r.State == state);
        var page = await runs.OrderByDescending(r => r.CreatedAt)
            .Take(20)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Results.Ok(page.Select(RunRow.From));
    }

    // Runs it again with the input it was given, from its first step.
    private static Task<IResult> Requeue(
        Guid id,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) => Again(id, fromCheckpoint: false, db, clock, ct);

    // Runs it again after its checkpoint, with what the checkpoint stored. The steps before it do
    // not run again; the steps after it do.
    private static Task<IResult> Resume(
        Guid id,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    ) => Again(id, fromCheckpoint: true, db, clock, ct);

    private static async Task<IResult> Again(
        Guid id,
        bool fromCheckpoint,
        ShopDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var run = await db.Runs.SingleOrDefaultAsync(r => r.Id == id, ct).ConfigureAwait(false);
        if (run is null)
            return Problems.NotFound();
        if (run.State is not (RunState.Failed or RunState.Cancelled))
            return Problems.Refused(
                "NOT_FAILED",
                "Only a failed or cancelled run can be run again."
            );
        if (fromCheckpoint && run.Checkpoint is null)
            return Problems.Refused(
                "CANNOT_RESUME",
                "The run stored no checkpoint to resume from."
            );

        var again = run.Again(clock.GetUtcNow().UtcDateTime, fromCheckpoint);
        db.Runs.Add(again);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new Outcome(Success: true, "Run queued.", again.Id));
    }
}
