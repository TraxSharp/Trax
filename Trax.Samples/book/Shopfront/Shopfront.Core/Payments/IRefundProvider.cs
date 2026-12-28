namespace Shopfront.Payments;

// Gives back part or all of a charge the payment provider took.
public interface IRefundProvider
{
    // Returns the provider's id for the refund.
    Task<string> Refund(string transactionId, decimal amount, CancellationToken cancellationToken);
}
