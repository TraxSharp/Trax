using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Data;
using ShopfrontPlain.Hosting;

namespace ShopfrontPlain.Parcels;

// Moves parcels whose timer is due. A delivered parcel moves its checkout to Delivered.
public sealed class ParcelTimers(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<ParcelTimers> logger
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
                .Parcels.Where(p => p.DueAt <= now)
                .OrderBy(p => p.DueAt)
                .Take(100)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            foreach (var parcel in due)
            {
                parcel.Revision++;
                if (parcel.State == ParcelState.Packed)
                {
                    parcel.State = ParcelState.InTransit;
                    parcel.DueAt = now + Parcel.StepTime;
                    continue;
                }
                parcel.State = ParcelState.Delivered;
                parcel.DueAt = null;
                var checkout = await db
                    .Checkouts.SingleAsync(c => c.Id == parcel.CheckoutId, ct)
                    .ConfigureAwait(false);
                CheckoutRules.Delivered(db, checkout, parcel.Id, now);
            }
            try
            {
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another worker moved one first. The next pass reads them again.
                logger.LogDebug("A parcel changed while its timer was handled.");
            }
            return due.Count > 0;
        }
    }
}
