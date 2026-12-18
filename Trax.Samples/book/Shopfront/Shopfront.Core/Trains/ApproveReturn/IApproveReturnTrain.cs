using Shopfront.Trains.ReturnOrder;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.ApproveReturn;

public interface IApproveReturnTrain : IServiceTrain<ReturnOrderInput, ReturnOrderOutput>;
