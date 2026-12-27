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

[TraxMutation(GraphQLOperation.Run)]
[TraxAuthorize(Roles = Roles.Customer)]
[TraxRunProgress]
public partial class PlaceOrderTrain : ServiceTrain<PlaceOrderInput, PlaceOrderOutput>
{
    protected override Task<Either<Exception, PlaceOrderOutput>> Junctions() =>
        // The customer the order is for: the caller, or the owner of the checkout that placed it.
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
            .Chain<QueueFulfilmentJunction>()
            .Resolve();
}
