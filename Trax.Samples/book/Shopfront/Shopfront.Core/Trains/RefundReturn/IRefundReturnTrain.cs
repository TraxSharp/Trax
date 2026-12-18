using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.RefundReturn;

public interface IRefundReturnTrain : IServiceTrain<RefundReturnInput, RefundOutcome>;
