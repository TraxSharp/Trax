using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Payments;

namespace ShopfrontPlain.PlaceOrder;

public sealed class TakePayment(
    IPaymentProvider payments,
    Inventory inventory,
    ILogger<TakePayment> logger
)
{
    // Every try of one checkout's order carries the same key, so a retry is never charged twice.
    // An order placed directly has no checkout, and no key.
    public async Task<Payment> Run(
        string customerId,
        PlaceOrderInput order,
        PricedCart cart,
        string? idempotencyKey,
        CancellationToken ct
    )
    {
        ChargeResult charge;
        try
        {
            charge = await payments
                .Charge(customerId, order.PaymentToken, cart.Total, idempotencyKey, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // However the charge failed, the order stops here, so its stock goes back, even when
            // the run itself was cancelled.
            await inventory
                .Release(cart.Quantities(), CancellationToken.None)
                .ConfigureAwait(false);
            logger.LogInformation("Released the stock of {Count} lines", cart.Lines.Count);

            if (ex is PaymentDeclinedException)
                throw new OrderRefusedException(ex.Message);
            throw;
        }

        logger.LogInformation(
            "Charged {Total} as {TransactionId}",
            cart.Total,
            charge.TransactionId
        );
        return new Payment(charge.TransactionId, cart.Total, charge.ReceiptUrl);
    }
}
