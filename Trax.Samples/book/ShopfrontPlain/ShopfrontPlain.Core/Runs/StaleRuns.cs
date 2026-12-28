using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Data;
using ShopfrontPlain.Failures;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Staff;

namespace ShopfrontPlain.Runs;

// The hub's sweep of runs whose worker died: a run still running past its timeouts is failed, its
// checkout moved on, and staff told. A run that started is never started again by itself, since
// running it twice might pack a parcel twice; staff requeue or resume it.
public sealed class StaleRuns(
    IServiceScopeFactory scopes,
    RunTimings timings,
    StaffFailureHook staff,
    TimeProvider clock,
    ILogger<StaleRuns> logger
) : IJobRunner
{
    public const string Reason =
        "Job was stuck InProgress beyond the configured stale in-progress timeout";

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            var now = clock.GetUtcNow().UtcDateTime;
            var cutoff = now - timings.StaleAfter;
            var failure = new TimeoutException(Reason);
            var failureClass = FailureClassifier.Classify(failure)?.ToString();
            var stale = await db
                .Runs.FromSql(
                    $"""
                    UPDATE shop."Runs"
                    SET "State" = 'Failed', "EndedAt" = {now}, "FailureReason" = {Reason},
                        "FailureException" = {nameof(TimeoutException)},
                        "FailureClass" = {failureClass}
                    WHERE "State" = 'Running' AND "StartedAt" < {cutoff}
                    RETURNING *
                    """
                )
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (var run in stale)
            {
                logger.LogWarning("Run {RunId} of {Name} was given up on.", run.Id, run.Name);
                if (
                    run.CheckoutId is { } checkoutId
                    && await db
                        .Checkouts.SingleOrDefaultAsync(c => c.Id == checkoutId, ct)
                        .ConfigureAwait(false)
                        is { } checkout
                )
                    CheckoutRules.Settle(db, checkout, run.Id, output: null, now);
            }
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            foreach (var run in stale)
                await staff.OnFailed(run, failure, ct).ConfigureAwait(false);
            return stale.Count > 0;
        }
    }
}
