using ShopfrontPlain.Data;
using ShopfrontPlain.Fraud;
using ShopfrontPlain.Runs;

namespace ShopfrontPlain.PlaceOrder;

// Places an order, step by step, each step recorded on the run: price the cart, ask whether it
// looks like fraud and hold it if so, reserve the stock, take the payment, and confirm the order
// with its fulfilment queued. A failure stops the run where it happened and is thrown on.
public sealed class PlaceOrderService(
    RunLog runs,
    IShopCaller caller,
    PriceCart priceCart,
    AssessRisk assessRisk,
    FraudCheck fraud,
    ReserveStock reserveStock,
    TakePayment takePayment,
    ConfirmOrder confirmOrder,
    ILogger<PlaceOrderService> logger
)
{
    public const string Name = "PlaceOrder";

    // An order placed on a request, as the caller.
    public async Task<(Guid RunId, PlaceOrderOutput Output)> Place(
        PlaceOrderInput input,
        CancellationToken ct
    )
    {
        var run = await runs.Start(Name, caller.CustomerId, input).ConfigureAwait(false);
        return (run.Id, await Run(run, input, idempotencyKey: null, ct).ConfigureAwait(false));
    }

    public async Task<PlaceOrderOutput> Run(
        Run run,
        PlaceOrderInput input,
        string? idempotencyKey,
        CancellationToken ct
    )
    {
        try
        {
            var customer = await runs.Step(
                    run,
                    "IdentifyCustomer",
                    () =>
                        Task.FromResult(
                            caller.CustomerId
                                ?? throw new OrderRefusedException("Sign in to place an order.")
                        )
                )
                .ConfigureAwait(false);
            var cart = await runs.Step(run, "PriceCart", () => priceCart.Run(input, ct))
                .ConfigureAwait(false);
            var risk = await runs.Step(run, "AssessRisk", () => assessRisk.Run(customer, cart, ct))
                .ConfigureAwait(false);
            var decision = await runs.Step(run, "LooksFraudulent", () => fraud.Decide(risk, ct))
                .ConfigureAwait(false);
            // Before anything is reserved or charged, so a held order has nothing to undo.
            if (decision.Hold)
                await runs.Step(run, "RefuseOrder", () => Refuse(risk)).ConfigureAwait(false);
            await runs.Step(run, "ReserveStock", () => reserveStock.Run(cart, ct))
                .ConfigureAwait(false);
            var payment = await runs.Step(
                    run,
                    "TakePayment",
                    () => takePayment.Run(customer, input, cart, idempotencyKey, ct),
                    p => new { p.TransactionId, p.Amount }
                )
                .ConfigureAwait(false);
            var output = await runs.Step(
                    run,
                    "ConfirmOrder",
                    () => confirmOrder.Run(customer, cart, payment, ct)
                )
                .ConfigureAwait(false);

            await runs.Complete(run, output).ConfigureAwait(false);
            return output;
        }
        catch (Exception e)
        {
            await runs.Fail(run, e).ConfigureAwait(false);
            throw;
        }
    }

    private Task Refuse(OrderRisk risk)
    {
        logger.LogWarning(
            "Held a first order of {Total} from {CustomerId}",
            risk.Total,
            risk.CustomerId
        );
        throw new OrderRefusedException(
            "We could not take this order without a check. You have not been charged."
        );
    }
}
