using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;

namespace ShopfrontPlain.Returns;

// Claims one queued check, runs it, records the run and moves the return on. The worker calls it
// in a loop; the tests call it directly.
public sealed class ReturnCheckRunner(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<ReturnCheckRunner> logger
) : IJobRunner
{
    // False when nothing was queued.
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            var job = await ClaimAsync(db, ct).ConfigureAwait(false);
            if (job is null)
                return false;
            // The check reads orders as the return's owner.
            scope.ServiceProvider.GetRequiredService<RunCaller>().CustomerId = job.CustomerId;

            var run = new ReturnCheckRun
            {
                JobId = job.Id,
                ReturnId = job.ReturnId,
                StartedAt = clock.GetUtcNow().UtcDateTime,
            };
            db.ReturnCheckRuns.Add(run);
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);

            var check = scope.ServiceProvider.GetRequiredService<IOrderCheck>();
            var (to, outcome, error) = await CheckAsync(check, job, ct).ConfigureAwait(false);

            // Saved even when the host is stopping, so a called-off check still lands as Unchecked.
            var ret = await db
                .OrderReturns.SingleAsync(r => r.Id == job.ReturnId, CancellationToken.None)
                .ConfigureAwait(false);
            var end = clock.GetUtcNow().UtcDateTime;
            if (ret.State == ReturnState.Checking)
            {
                ReturnRules.Move(db, ret, to, outcome, "return-check-worker", end);
                // An accepted return is refunded, against the order the check just found.
                if (
                    to == ReturnState.Accepted
                    && Guid.TryParse(job.OrderId, out var orderId)
                    && await db
                        .Orders.SingleOrDefaultAsync(o => o.Id == orderId, CancellationToken.None)
                        .ConfigureAwait(false)
                        is { } order
                )
                    QueueRefund.Add(db, ret, order, end);
            }
            job.DoneAt = end;
            run.EndedAt = end;
            run.Outcome = outcome;
            run.Error = error;
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }
    }

    // SKIP LOCKED lets several workers claim different jobs without waiting on each other.
    private async Task<ReturnCheckJob?> ClaimAsync(ShopDbContext db, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var claimed = await db
            .ReturnCheckJobs.FromSql(
                $"""
                UPDATE shop."ReturnCheckJobs"
                SET "ClaimedAt" = {now}, "ClaimedBy" = {WorkerIdentity.Current}
                WHERE "Id" = (
                    SELECT "Id" FROM shop."ReturnCheckJobs"
                    WHERE "ClaimedAt" IS NULL
                    ORDER BY "Id"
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

    private async Task<(ReturnState To, string Outcome, string? Error)> CheckAsync(
        IOrderCheck check,
        ReturnCheckJob job,
        CancellationToken ct
    )
    {
        try
        {
            return await check
                .IsTheirOrderAsync(job.OrderId, job.CustomerId, ct)
                .ConfigureAwait(false)
                ? (ReturnState.Accepted, "accepted", null)
                : (ReturnState.Refused, "refused", null);
        }
        catch (OperationCanceledException)
        {
            return (ReturnState.Unchecked, "cancelled", null);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The check of return {ReturnId} failed.", job.ReturnId);
            return (ReturnState.Unchecked, "failed", e.ToString());
        }
    }
}
