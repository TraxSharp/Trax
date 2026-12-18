namespace ShopfrontPlain.Refunds;

public interface IReturnReader
{
    Task<ReturnReading> Read(string reason, decimal paid, CancellationToken cancellationToken);
}
