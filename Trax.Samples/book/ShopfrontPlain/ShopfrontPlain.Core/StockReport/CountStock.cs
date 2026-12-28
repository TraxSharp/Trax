using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;

namespace ShopfrontPlain.StockReport;

// Every product and its stock, and the total.
public sealed class CountStock(ShopDbContext db, TimeProvider clock, ILogger<CountStock> logger)
{
    public async Task<StockReportOutput> Run(CancellationToken ct)
    {
        var lines = await db
            .Products.OrderBy(p => p.Sku)
            .Select(p => new StockLine(p.Sku, p.Stock))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var report = new StockReportOutput(
            clock.GetUtcNow().UtcDateTime,
            lines.Sum(l => l.Stock),
            lines
        );
        logger.LogInformation(
            "Counted {Units} units across {Products} products",
            report.Units,
            lines.Count
        );
        return report;
    }
}
