using System.Text.Json;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Restock;
using ShopfrontPlain.Runs;
using ShopfrontPlain.StockReport;

namespace ShopfrontPlain.Scheduling;

// Claims one queued run of the scheduled work and runs it: the stock report, the low-stock check
// or the restock. A failure is recorded and staff told; the hub's scheduler decides on a retry.
public sealed class ScheduledWorkRunner(
    IServiceScopeFactory scopes,
    RunTimings timings,
    TimeProvider clock,
    ILogger<ScheduledWorkRunner> logger
) : IJobRunner
{
    private static readonly string[] Names =
    [
        StockReportOutput.RunName,
        LowStockCheckInput.RunName,
        RestockInput.RunName,
    ];

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            var runs = services.GetRequiredService<RunLog>();
            Run? run = null;
            foreach (var name in Names)
            {
                run = await runs.Claim(name, WorkerIdentity.Current, ct).ConfigureAwait(false);
                if (run is not null)
                    break;
            }
            if (run is null)
                return false;

            using var timeout = new CancellationTokenSource(timings.JobTimeout, clock);
            using var job = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            try
            {
                var output = await Execute(services, runs, run, job.Token).ConfigureAwait(false);
                await runs.Complete(run, output).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                await runs.Fail(run, e).ConfigureAwait(false);
                logger.LogWarning(e, "Scheduled run {RunId} of {Name} failed.", run.Id, run.Name);
            }
            return true;
        }
    }

    private static async Task<object> Execute(
        IServiceProvider services,
        RunLog runs,
        Run run,
        CancellationToken ct
    )
    {
        var inventory = services.GetRequiredService<Inventory>();
        switch (run.Name)
        {
            case StockReportOutput.RunName:
                return await runs.Step(
                        run,
                        "CountStock",
                        () => services.GetRequiredService<CountStock>().Run(ct)
                    )
                    .ConfigureAwait(false);

            case LowStockCheckInput.RunName:
                var check = Input<LowStockCheckInput>(run);
                var low = await runs.Step(
                        run,
                        "FindLowStock",
                        () => inventory.LowStock(check.Threshold, ct)
                    )
                    .ConfigureAwait(false);
                await runs.Step(
                        run,
                        "NotifyStaff",
                        () => services.GetRequiredService<NotifyLowStock>().Run(low, ct)
                    )
                    .ConfigureAwait(false);
                return new { LowSkus = low };

            default:
                var restock = Input<RestockInput>(run);
                var shortSkus = await runs.Step(
                        run,
                        "FindShortProducts",
                        () => inventory.LowStock(restock.Threshold, ct)
                    )
                    .ConfigureAwait(false);
                return await runs.Step(
                        run,
                        "ReceiveDelivery",
                        () => services.GetRequiredService<ReceiveDelivery>().Run(shortSkus, ct)
                    )
                    .ConfigureAwait(false);
        }
    }

    private static T Input<T>(Run run) =>
        JsonSerializer.Deserialize<T>(run.Input, RunJson.Options)
        ?? throw new InvalidOperationException($"Run {run.Id} has no input.");
}
