namespace ShopfrontPlain.Restock;

public sealed record RestockInput(int Threshold = 3)
{
    public const string RunName = "Restock";
}
