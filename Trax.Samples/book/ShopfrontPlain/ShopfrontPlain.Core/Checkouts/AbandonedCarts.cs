using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;

namespace ShopfrontPlain.Checkouts;

// Moves carts left alone past their timer to Abandoned, with or without anyone watching.
public sealed class AbandonedCarts(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<AbandonedCarts> logger
) : IJobRunner
{
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            var now = clock.GetUtcNow().UtcDateTime;
            var due = await db
                .Checkouts.Where(c => c.State == CheckoutState.Cart && c.DueAt <= now)
                .OrderBy(c => c.DueAt)
                .Take(100)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            foreach (var checkout in due)
                CheckoutRules.Abandon(db, checkout, now);
            try
            {
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A customer moved one of them first, which restarted its timer. The next pass
                // reads them again.
                logger.LogDebug("A cart changed while it was being abandoned.");
            }
            return due.Count > 0;
        }
    }
}
