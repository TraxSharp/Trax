using ShopfrontPlain.Restock;
using ShopfrontPlain.StockReport;

namespace ShopfrontPlain.Scheduling;

// The shop's scheduled work.
public static class ShopSchedules
{
    public const string StockReport = "stock-report";
    public const string LowStockCheck = "low-stock-check";
    public const string Restock = "restock";

    // The parent comes before its dependent.
    public static IReadOnlyList<ScheduleDefinition> All(bool development) =>
        [
            new(StockReport, StockReportOutput.RunName, new { })
            {
                DailyAtHour = 2,
                // The shop's holidays: no count, and none the morning after.
                ExcludedDates = [new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 1)],
                SkipMissed = true,
                Variance = TimeSpan.FromMinutes(10),
            },
            // After each report that succeeds, and not after one that fails or is skipped.
            new(LowStockCheck, LowStockCheckInput.RunName, new LowStockCheckInput(Threshold: 3))
            {
                Parent = StockReport,
            },
            new(Restock, RestockInput.RunName, new RestockInput(Threshold: 3))
            {
                Every = development ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1),
                MaxRetries = 2,
            },
        ];
}
