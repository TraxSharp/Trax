using Shopfront.Inventory;
using Shopfront.Payments;
using Shopfront.Trains.PlaceOrder.Models;
using Trax.Core.Exceptions;
using Trax.StateMachine.Persistence;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class TakePaymentJunction(
    IPaymentProvider payments,
    Catalogue catalogue,
    IServiceProvider services,
    ILogger<TakePaymentJunction> logger
)
{
    public async Task<Payment> Run(
        Customer customer,
        PlaceOrderInput order,
        PricedCart cart,
        StockReservation reservation,
        CancellationToken ct
    )
    {
        ChargeResult charge;
        try
        {
            charge = await payments
                .Charge(customer.Id, order.PaymentToken, cart.Total, IdempotencyKey(), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // However the charge failed, the order stops here, so its stock goes back, even when
            // the run itself was cancelled.
            await catalogue
                .Release([.. cart.Lines.Select(l => (l.Sku, l.Quantity))], CancellationToken.None)
                .ConfigureAwait(false);
            logger.LogInformation("Released reservation {ReservationId}", reservation.Id);

            if (ex is PaymentDeclinedException)
                throw new TrainException(ex.Message);
            throw;
        }

        logger.LogInformation(
            "Charged {Total} as {TransactionId}",
            cart.Total,
            charge.TransactionId
        );
        return new Payment(charge.TransactionId, cart.Total, charge.ReceiptUrl);
    }

    // Every try of one checkout's order carries the same key, so a retry is never charged twice.
    // InvokedRun resolves only in a run a machine invoked, and throws in any other.
    private string? IdempotencyKey()
    {
        try
        {
            return services.GetService<InvokedRun>() is { } checkout
                ? $"checkout:{checkout.InstanceId}"
                : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
