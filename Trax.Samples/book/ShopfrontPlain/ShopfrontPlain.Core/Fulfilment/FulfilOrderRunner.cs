using System.Text.Json;
using ShopfrontPlain.Couriers;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Fulfilment;

// Claims one queued fulfilment and runs it: the box and the courier's rates side by side, then the
// label, stored on the run, then the packing. A run resumed by staff starts from the stored label,
// so it never buys a second one.
public sealed class FulfilOrderRunner(
    IServiceScopeFactory scopes,
    RunTimings timings,
    TimeProvider clock,
    ILogger<FulfilOrderRunner> logger
) : IJobRunner
{
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            var runs = services.GetRequiredService<RunLog>();
            var run = await runs.Claim(FulfilOrderInput.RunName, WorkerIdentity.Current, ct)
                .ConfigureAwait(false);
            if (run is null)
                return false;

            using var timeout = new CancellationTokenSource(timings.JobTimeout, clock);
            using var job = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            try
            {
                var output = await Fulfil(services, runs, run, job.Token).ConfigureAwait(false);
                await runs.Complete(run, output).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                // Recorded on the run, and staff told.
                await runs.Fail(run, e).ConfigureAwait(false);
                logger.LogWarning(e, "Fulfilment run {RunId} failed.", run.Id);
            }
            return true;
        }
    }

    private static async Task<FulfilOrderOutput> Fulfil(
        IServiceProvider services,
        RunLog runs,
        Run run,
        CancellationToken ct
    )
    {
        var order =
            JsonSerializer.Deserialize<FulfilOrderInput>(run.Input, RunJson.Options)
            ?? throw new InvalidOperationException($"Run {run.Id} has no input.");
        var label = run.Checkpoint is { } stored
            ? JsonSerializer.Deserialize<ShippingLabel>(stored, RunJson.Options)
            : null;

        if (label is null)
        {
            var (box, rates) = await runs.Step(
                    run,
                    "ChooseBoxAndGetRates",
                    () => BoxAndRates(services, order, ct),
                    r => new { r.Box, r.Rates }
                )
                .ConfigureAwait(false);
            var bought = await runs.Step(
                    run,
                    "BuyLabel",
                    () => services.GetRequiredService<BuyLabel>().Run(order, box, rates, ct)
                )
                .ConfigureAwait(false);
            await runs.Checkpoint(run, bought).ConfigureAwait(false);
            label = bought;
        }

        var packed = label;
        return await runs.Step(
                run,
                "PackOrder",
                () => services.GetRequiredService<PackOrder>().Run(order, packed, ct)
            )
            .ConfigureAwait(false);
    }

    // The two lookups do not depend on each other, so they run at once. When one fails the other
    // is called off.
    private static async Task<(Box Box, CourierRates Rates)> BoxAndRates(
        IServiceProvider services,
        FulfilOrderInput order,
        CancellationToken ct
    )
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var box = services.GetRequiredService<IWarehouse>().ChooseBox(order.Items, both.Token);
        var rates = services.GetRequiredService<ICourier>().Rates(both.Token);
        var first = await Task.WhenAny(box, rates).ConfigureAwait(false);
        if (first.IsFaulted)
            await both.CancelAsync().ConfigureAwait(false);
        return (await box.ConfigureAwait(false), await rates.ConfigureAwait(false));
    }
}
