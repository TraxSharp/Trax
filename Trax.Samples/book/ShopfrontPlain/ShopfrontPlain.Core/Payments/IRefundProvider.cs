namespace ShopfrontPlain.Payments;

public interface IRefundProvider
{
    // Gives money back against a charge, and returns the refund's id.
    Task<string> Refund(string transactionId, decimal amount, CancellationToken cancellationToken);
}
