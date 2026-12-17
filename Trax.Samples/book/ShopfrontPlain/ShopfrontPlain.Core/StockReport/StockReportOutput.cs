namespace ShopfrontPlain.StockReport;

public sealed record StockReportOutput(DateTime TakenAt, int Units, IReadOnlyList<StockLine> Lines)
{
    public const string RunName = "StockReport";
}
