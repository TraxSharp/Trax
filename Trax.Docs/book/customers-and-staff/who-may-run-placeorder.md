---
title: "6.4 Who may run PlaceOrder"
description: "Chapter 6 of the Trax book, section 4: Who may run PlaceOrder."
type: tutorial
area: general
parent: "6. Customers and staff"
grand_parent: The Trax book
nav_order: 4
snippet_context: none
follows: book/customers-and-staff/roles-and-a-development-signing-key
---

# 6.4 Who may run PlaceOrder

`[TraxAuthorize]` on a train says who may run it.

## The customer is the caller

The customer used to be a field of the input, which let anyone order as anyone. It comes from the
caller now, and the input carries only what the caller chooses: the lines and the payment token.

`Trains/PlaceOrder/PlaceOrderInput.cs`:

```csharp compile=app file=Trains/PlaceOrder/PlaceOrderInput.cs
using Shopfront.Trains.PlaceOrder.Models;

namespace Shopfront.Trains.PlaceOrder;

public record PlaceOrderInput
{
    public required IReadOnlyList<OrderLine> Lines { get; init; }
    public required string PaymentToken { get; init; }
}
```

The first step asks who the caller is and puts the answer in Memory, and every later junction reads
it from there.

`Trains/PlaceOrder/Models/Customer.cs`:

```csharp compile=app file=Trains/PlaceOrder/Models/Customer.cs
namespace Shopfront.Trains.PlaceOrder.Models;

internal sealed record Customer(string Id);
```

`Trains/PlaceOrder/PlaceOrderTrain.cs`:

```csharp compile=app file=Trains/PlaceOrder/PlaceOrderTrain.cs
using Shopfront.Auth;
using Shopfront.Fraud;
using Shopfront.Trains.PlaceOrder.Junctions;
using Shopfront.Trains.PlaceOrder.Models;
using Trax.Api.Auth;
using Trax.Core.Exceptions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.PlaceOrder;

[TraxAuthorize(Roles = Roles.Customer)]
public partial class PlaceOrderTrain : ServiceTrain<PlaceOrderInput, PlaceOrderOutput>
{
    protected override Task<Either<Exception, PlaceOrderOutput>> Junctions() =>
        // The customer the order is for: the caller.
        Chain(
                "IdentifyCustomerJunction",
                (PlaceOrderInput _, TraxCaller caller) =>
                    new Customer(
                        caller.UserKey ?? throw new TrainException("Sign in to place an order.")
                    )
            )
            .Chain<PriceCartJunction>()
            .Chain<AssessRiskJunction>()
            .Gate<OrderRisk, LooksFraudulent>(gate =>
                gate.Yes(hold => hold.Chain<RefuseOrderJunction>())
                    .No(take => take)
                    .Shadow<ICandidateFraudDecider>()
                    .WaitForShadows(TimeSpan.FromSeconds(1))
            )
            .Chain<ReserveStockJunction>()
            .Chain<TakePaymentJunction>()
            .Chain<ConfirmOrderJunction>()
            .Resolve();
}
```

The attribute is checked where a train is run on someone's behalf: through
`ITrainExecutionService`, which the GraphQL API of the next chapter also uses. It is not checked
when code that is already trusted runs a train directly, through its interface or the train bus,
as the tests do and as the scheduler will. [Where authorization is
checked](/docs/security/where-authorization-is-checked) has the full map.

The first step is too small for a class of its own, so it is written inline: a name, which the
run's record shows like any junction's, and a function. Each parameter is found as a junction's
is, in Memory by its type and then in the container. `TraxCaller` is Trax's view of whoever is
signed in, and never throws: `UserKey` is their qualified id, or null when nobody is, and a run
with no caller stops here rather than placing an order for nobody.

The junctions that used the input's customer take the `Customer` from Memory instead.

`Trains/PlaceOrder/Junctions/AssessRiskJunction.cs`:

```csharp compile=app file=Trains/PlaceOrder/Junctions/AssessRiskJunction.cs
using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Shopfront.Fraud;
using Shopfront.Trains.PlaceOrder.Models;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class AssessRiskJunction(IShopfrontDbContext db)
{
    public async Task<OrderRisk> Run(Customer customer, PricedCart cart, CancellationToken ct)
    {
        var ordered = await db
            .Orders.AnyAsync(o => o.CustomerId == customer.Id, ct)
            .ConfigureAwait(false);
        return new OrderRisk(customer.Id, cart.Total, FirstOrder: !ordered);
    }
}
```

`Trains/PlaceOrder/Junctions/TakePaymentJunction.cs`:

```csharp compile=app file=Trains/PlaceOrder/Junctions/TakePaymentJunction.cs
using Shopfront.Inventory;
using Shopfront.Payments;
using Shopfront.Trains.PlaceOrder.Models;
using Trax.Core.Exceptions;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class TakePaymentJunction(
    IPaymentProvider payments,
    Catalogue catalogue,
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
                .Charge(customer.Id, order.PaymentToken, cart.Total, ct)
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
}
```

`Trains/PlaceOrder/Junctions/ConfirmOrderJunction.cs`:

```csharp compile=app file=Trains/PlaceOrder/Junctions/ConfirmOrderJunction.cs
using Shopfront.Data;
using Shopfront.Data.Models;
using Shopfront.Trains.PlaceOrder.Models;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class ConfirmOrderJunction(
    IShopfrontDbContext db,
    ILogger<ConfirmOrderJunction> logger
)
{
    public async Task<PlaceOrderOutput> Run(
        Customer customer,
        PricedCart cart,
        Payment payment,
        CancellationToken ct
    )
    {
        var order = new Order
        {
            Id = Guid.NewGuid(),
            CustomerId = customer.Id,
            Total = cart.Total,
            TransactionId = payment.TransactionId,
            PlacedAt = DateTime.UtcNow,
            Items =
            [
                .. cart.Lines.Select(l => new OrderItem
                {
                    Sku = l.Sku,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                }),
            ],
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        logger.LogInformation("Confirmed order {OrderId}", order.Id);
        return new PlaceOrderOutput(order.Id, order.Total, order.TransactionId, payment.ReceiptUrl);
    }
}
```

## SDK Reference

> [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize) | [TraxCaller](/docs/sdk-reference/api-auth/trax-caller) | [Chain](/docs/sdk-reference/train-methods/chain) | [ITrainExecutionService](/docs/sdk-reference/mediator-api/i-train-execution-service) | [Scope a data context to the caller](/docs/effect/scope-a-data-context-to-the-caller) | [Effect data testing](/docs/sdk-reference/testing/effect-data-testing) | [TraxHubTests](/docs/sdk-reference/testing/graphql-testing) | [TrainTestHost](/docs/sdk-reference/testing/mediator-testing)

---

Next: [6.5 A customer reads their own orders](/docs/book/customers-and-staff/a-customer-reads-their-own-orders)
