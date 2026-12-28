using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Runs;

namespace ShopfrontPlain.Checkouts;

// Claims one order a checkout queued, places it as the checkout's owner, and moves the checkout
// on with the outcome.
public sealed class PlaceOrderRunner(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<PlaceOrderRunner> logger
) : IJobRunner
{
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        Run? run;
        PlaceOrderOutput? output = null;
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            run = await services
                .GetRequiredService<RunLog>()
                .Claim(PlaceOrderService.Name, WorkerIdentity.Current, ct)
                .ConfigureAwait(false);
            if (run is null)
                return false;

            // Nobody is signed in here: the order is the checkout's owner's.
            services.GetRequiredService<RunCaller>().CustomerId = run.CustomerId;
            var input =
                JsonSerializer.Deserialize<PlaceOrderInput>(run.Input, RunJson.Options)
                ?? throw new InvalidOperationException($"Run {run.Id} has no input.");
            try
            {
                output = await services
                    .GetRequiredService<PlaceOrderService>()
                    .Run(run, input, $"checkout:{run.CheckoutId}", ct)
                    .ConfigureAwait(false);
            }
            catch (Exception e)
            {
                // Recorded on the run already; the checkout takes Failed below.
                logger.LogInformation(e, "Placing the order of run {RunId} failed.", run.Id);
            }
        }

        if (run.CheckoutId is { } checkoutId)
            await Settle(checkoutId, run.Id, output).ConfigureAwait(false);
        return true;
    }

    // In a scope of its own: the run's context may hold a failed step's unsaved changes. Saved
    // even when the host is stopping, so a called-off run still moves its checkout.
    private async Task Settle(Guid checkoutId, Guid runId, PlaceOrderOutput? output)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            var checkout = await db
                .Checkouts.SingleAsync(c => c.Id == checkoutId, CancellationToken.None)
                .ConfigureAwait(false);
            if (CheckoutRules.Settle(db, checkout, runId, output, clock.GetUtcNow().UtcDateTime))
                await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }
}
