using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Mail;
using ShopfrontPlain.Payments;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Staff;

namespace ShopfrontPlain.Refunds;

// Claims one refund that is due and tries it: read the reason, refund or ask staff, email the
// customer. Each answer and the refund are saved on the row as soon as they are had, so a retry
// reads them back: it never asks the reader again or refunds twice. A failure is tried again after
// a backoff, twice at most, and each try is a run in the run log.
public sealed class RefundRunner(
    IServiceScopeFactory scopes,
    RunTimings timings,
    TimeProvider clock,
    ILogger<RefundRunner> logger
) : IJobRunner
{
    public const string RunName = "RefundReturn";
    public const int MaxRetries = 2;
    public const decimal ReturnPostage = 4.95m;

    // How sure the reader must be to refund without a person checking it.
    public const double PayNowAtLeast = 0.8;

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ShopDbContext>();
            var refund = await ClaimAsync(db, ct).ConfigureAwait(false);
            if (refund is null)
                return false;

            var runs = services.GetRequiredService<RunLog>();
            var run = await runs.Start(
                    RunName,
                    refund.CustomerId,
                    new { refund.ReturnId, refund.OrderId }
                )
                .ConfigureAwait(false);
            try
            {
                await Try(services, db, runs, run, refund, ct).ConfigureAwait(false);
                refund.State = RefundState.Done;
                refund.NextTryAt = null;
                await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                await runs.Complete(
                        run,
                        new
                        {
                            refund.Amount,
                            refund.Refunded,
                            refund.RefundId,
                        }
                    )
                    .ConfigureAwait(false);
            }
            catch (Exception e)
            {
                refund.Failures++;
                var giveUp = refund.Failures > MaxRetries;
                refund.State = giveUp ? RefundState.Failed : RefundState.Waiting;
                refund.NextTryAt = giveUp
                    ? null
                    : clock.GetUtcNow().UtcDateTime + timings.RetryDelayAfter(refund.Failures);
                await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                await runs.Fail(run, e).ConfigureAwait(false);
                logger.LogWarning(e, "Refund of return {ReturnId} failed.", refund.ReturnId);
            }
            return true;
        }
    }

    // Takes the refund due longest ago and pushes its next try past the job's timeout, so a worker
    // that dies holding it lets another take it then.
    private async Task<Refund?> ClaimAsync(ShopDbContext db, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var lease = now + timings.StaleAfter;
        var claimed = await db
            .Refunds.FromSql(
                $"""
                UPDATE shop."Refunds"
                SET "NextTryAt" = {lease}
                WHERE "ReturnId" = (
                    SELECT "ReturnId" FROM shop."Refunds"
                    WHERE "State" = 'Waiting' AND "NextTryAt" <= {now}
                    ORDER BY "NextTryAt"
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

    private static async Task Try(
        IServiceProvider services,
        ShopDbContext db,
        RunLog runs,
        Run run,
        Refund refund,
        CancellationToken ct
    )
    {
        if (refund.Fault is null || refund.PayNow is null)
        {
            var reading = await runs.Step(
                    run,
                    "ReadTheReturn",
                    () =>
                        services
                            .GetRequiredService<IReturnReader>()
                            .Read(refund.Reason, refund.Paid, ct)
                )
                .ConfigureAwait(false);
            refund.Fault = reading.Fault;
            refund.PayNow = reading.PayNow;
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }

        if (refund.Refunded is null)
        {
            var amount =
                refund.Fault == WhatWentWrong.OurMistake
                    ? refund.Paid
                    : Math.Max(refund.Paid - ReturnPostage, 0m);
            if (refund.PayNow >= PayNowAtLeast)
            {
                refund.RefundId = await runs.Step(
                        run,
                        "IssueRefund",
                        () =>
                            services
                                .GetRequiredService<IRefundProvider>()
                                .Refund(refund.TransactionId, amount, ct)
                    )
                    .ConfigureAwait(false);
                refund.Refunded = true;
            }
            else
            {
                await runs.Step(run, "AskStaff", () => AskStaff(services, refund, amount, ct))
                    .ConfigureAwait(false);
                refund.Refunded = false;
            }
            refund.Amount = amount;
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await runs.Step(run, "EmailCustomer", () => Email(services, refund, ct))
            .ConfigureAwait(false);
    }

    private static Task AskStaff(
        IServiceProvider services,
        Refund refund,
        decimal amount,
        CancellationToken ct
    ) =>
        services
            .GetRequiredService<IStaffNotifier>()
            .Notify(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A refund of {amount:0.00} for order {refund.OrderId} waits for a person: \"{refund.Reason}\""
                ),
                ct
            );

    private static Task Email(IServiceProvider services, Refund refund, CancellationToken ct) =>
        services
            .GetRequiredService<ICustomerMailer>()
            .Send(
                refund.CustomerId,
                refund.Refunded == true
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"We have refunded {refund.Amount:0.00} for your return."
                    )
                    : "We have your return. A member of staff will look at it shortly.",
                ct
            );
}
