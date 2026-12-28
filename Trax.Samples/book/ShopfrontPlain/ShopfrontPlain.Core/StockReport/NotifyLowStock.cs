using ShopfrontPlain.Staff;

namespace ShopfrontPlain.StockReport;

// Tells staff which products are low, and says nothing when none are.
public sealed class NotifyLowStock(IStaffNotifier staff)
{
    public async Task Run(IReadOnlyList<string> lowSkus, CancellationToken ct)
    {
        if (lowSkus.Count > 0)
            await staff.Notify($"Low on {string.Join(", ", lowSkus)}.", ct).ConfigureAwait(false);
    }
}
