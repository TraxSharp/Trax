namespace ShopfrontPlain.Returns;

public interface IOrderCheck
{
    Task<bool> IsTheirOrderAsync(string? orderId, string customerId, CancellationToken ct);
}
