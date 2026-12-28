using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ShopfrontPlain.Data;
using ShopfrontPlain.Failures;
using ShopfrontPlain.Staff;

namespace ShopfrontPlain.Runs;

// Records runs and their steps. It keeps a context of its own, so a step's unsaved changes never
// ride along with the record, and it saves with no cancellation, so a stopped run is still
// recorded.
public sealed class RunLog(
    DbContextOptions<ShopDbContext> options,
    StaffFailureHook staff,
    TimeProvider clock,
    ILogger<RunLog> logger
) : IAsyncDisposable
{
    private readonly ShopDbContext db = new(options);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // A run started here and now, on a request.
    public async Task<Run> Start(string name, string? customerId, object input)
    {
        var run = Run.Queued(name, customerId, input, Now);
        run.State = RunState.Running;
        run.StartedAt = run.CreatedAt;
        db.Runs.Add(run);
        await Save().ConfigureAwait(false);
        return run;
    }

    // Takes the oldest queued run of this name whose subject no other run is working on. SKIP
    // LOCKED lets several workers claim different runs without waiting on each other; two that
    // race for one subject meet the unique index on running subjects, and the loser takes nothing.
    public async Task<Run?> Claim(string name, string worker, CancellationToken ct)
    {
        var now = Now;
        try
        {
            var claimed = await db
                .Runs.FromSql(
                    $"""
                    UPDATE shop."Runs"
                    SET "State" = 'Running', "StartedAt" = {now}, "ClaimedBy" = {worker}
                    WHERE "Id" = (
                        SELECT q."Id" FROM shop."Runs" q
                        WHERE q."State" = 'Queued' AND q."Name" = {name}
                        AND (q."SubjectKey" IS NULL OR NOT EXISTS (
                            SELECT 1 FROM shop."Runs" r
                            WHERE r."SubjectKey" = q."SubjectKey" AND r."State" = 'Running'))
                        ORDER BY q."CreatedAt"
                        LIMIT 1
                        FOR UPDATE SKIP LOCKED
                    )
                    RETURNING *
                    """
                )
                .ToListAsync(ct)
                .ConfigureAwait(false);
            return claimed.SingleOrDefault();
        }
        catch (PostgresException e)
            when (string.Equals(
                    e.SqlState,
                    PostgresErrorCodes.UniqueViolation,
                    StringComparison.Ordinal
                )
            )
        {
            return null;
        }
    }

    // Runs one step and records it. What the step returned is recorded as record picks it, so a
    // secret it hands on is left out of the record.
    public async Task<T> Step<T>(
        Run run,
        string name,
        Func<Task<T>> body,
        Func<T, object?>? record = null
    )
    {
        var step = new RunStep
        {
            RunId = run.Id,
            Name = name,
            State = RunState.Running,
            StartedAt = Now,
        };
        db.RunSteps.Add(step);
        await Save().ConfigureAwait(false);
        try
        {
            var result = await body().ConfigureAwait(false);
            step.State = RunState.Completed;
            step.Output = JsonSerializer.Serialize(
                record is null ? result : record(result),
                RunJson.Options
            );
            return result;
        }
        catch (Exception e)
        {
            step.State = e is OperationCanceledException ? RunState.Cancelled : RunState.Failed;
            step.FailureClass = FailureClassifier.Classify(e);
            step.FailureException = e.GetType().Name;
            run.FailureStep = name;
            throw;
        }
        finally
        {
            step.EndedAt = Now;
            await Save().ConfigureAwait(false);
        }
    }

    public Task Step(Run run, string name, Func<Task> body) =>
        Step<object?>(
            run,
            name,
            async () =>
            {
                await body().ConfigureAwait(false);
                return null;
            }
        );

    // Stores what a resume of this run starts from.
    public async Task Checkpoint(Run run, object value)
    {
        run.Checkpoint = JsonSerializer.Serialize(value, RunJson.Options);
        await Save().ConfigureAwait(false);
    }

    // A completed run needs no checkpoint any more.
    public async Task Complete(Run run, object output)
    {
        run.State = RunState.Completed;
        run.Checkpoint = null;
        run.Output = JsonSerializer.Serialize(output, RunJson.Options);
        run.EndedAt = Now;
        await Save().ConfigureAwait(false);
    }

    public async Task Fail(Run run, Exception e)
    {
        run.State = e is OperationCanceledException ? RunState.Cancelled : RunState.Failed;
        run.FailureClass = FailureClassifier.Classify(e);
        run.FailureException = e.GetType().Name;
        run.FailureReason = e.Message;
        run.EndedAt = Now;
        await Save().ConfigureAwait(false);

        // Telling staff never fails the run it is about.
        try
        {
            await staff.OnFailed(run, e, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception hookFailure)
        {
            logger.LogError(hookFailure, "Telling staff that run {RunId} failed failed.", run.Id);
        }
    }

    public ValueTask DisposeAsync() => db.DisposeAsync();

    private Task Save() => db.SaveChangesAsync(CancellationToken.None);
}
