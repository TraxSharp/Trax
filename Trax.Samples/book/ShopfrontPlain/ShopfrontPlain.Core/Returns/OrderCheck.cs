using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;

namespace ShopfrontPlain.Returns;

// Accepts a return only of an order the return's owner placed. An id that names no order of
// theirs, or is not an id at all, is refused rather than failed: the customer can fix it.
public sealed class OrderCheck(ShopDbContext db) : IOrderCheck
{
    public async Task<bool> IsTheirOrderAsync(
        string? orderId,
        string customerId,
        CancellationToken ct
    )
    {
        if (!Guid.TryParse(orderId, out var id))
            return false;

        return await db
            .Orders.AnyAsync(o => o.Id == id && o.CustomerId == customerId, ct)
            .ConfigureAwait(false);
    }
}
