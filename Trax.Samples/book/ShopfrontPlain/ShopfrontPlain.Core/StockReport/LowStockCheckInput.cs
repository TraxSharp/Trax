namespace ShopfrontPlain.StockReport;

public sealed record LowStockCheckInput(int Threshold = 3)
{
    public const string RunName = "LowStockCheck";
}
