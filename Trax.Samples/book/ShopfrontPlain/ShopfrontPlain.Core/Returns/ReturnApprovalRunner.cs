using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;

namespace ShopfrontPlain.Returns;

// Claims one return staff accepted, schedules its refund and moves it on: Accepted once the refund
// is scheduled, back to Unchecked for staff when it cannot be or is called off. The worker calls
// it in a loop; the tests call it directly.
public sealed class ReturnApprovalRunner(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<ReturnApprovalRunner> logger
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
            // The refund reads the order as the return's owner, not as the staff who accepted.
            scope.ServiceProvider.GetRequiredService<RunCaller>().CustomerId = job.CustomerId;

            var ret = await db
                .OrderReturns.SingleAsync(r => r.Id == job.ReturnId, CancellationToken.None)
                .ConfigureAwait(false);
            var scheduler = scope.ServiceProvider.GetRequiredService<IRefundScheduler>();
            var (to, outcome, error) = await ScheduleAsync(scheduler, ret, job, ct)
                .ConfigureAwait(false);

            // Saved even when the host is stopping, so a called-off refund lands as Unchecked.
            var end = clock.GetUtcNow().UtcDateTime;
            if (ret.State == ReturnState.Refunding)
                ReturnRules.Move(db, ret, to, outcome, "return-approval-worker", end);
            job.DoneAt = end;
            job.Outcome = outcome;
            job.Error = error;
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }
    }

    // SKIP LOCKED lets several workers claim different jobs without waiting on each other.
    private async Task<ReturnApprovalJob?> ClaimAsync(ShopDbContext db, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var claimed = await db
            .ReturnApprovalJobs.FromSql(
                $"""
                UPDATE shop."ReturnApprovalJobs"
                SET "ClaimedAt" = {now}, "ClaimedBy" = {WorkerIdentity.Current}
                WHERE "Id" = (
                    SELECT "Id" FROM shop."ReturnApprovalJobs"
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

    private async Task<(ReturnState To, string Outcome, string? Error)> ScheduleAsync(
        IRefundScheduler scheduler,
        OrderReturn ret,
        ReturnApprovalJob job,
        CancellationToken ct
    )
    {
        try
        {
            await scheduler
                .ScheduleAsync(ret, job.OrderId, clock.GetUtcNow().UtcDateTime, ct)
                .ConfigureAwait(false);
            return (ReturnState.Accepted, "scheduled", null);
        }
        catch (OperationCanceledException)
        {
            return (ReturnState.Unchecked, "cancelled", null);
        }
        catch (Exception e)
        {
            logger.LogWarning(
                e,
                "The refund of return {ReturnId} was not scheduled.",
                job.ReturnId
            );
            return (ReturnState.Unchecked, "failed", e.ToString());
        }
    }
}
