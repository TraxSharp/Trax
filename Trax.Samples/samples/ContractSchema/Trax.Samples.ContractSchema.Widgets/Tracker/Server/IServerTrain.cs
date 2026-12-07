using Trax.Effect.Services.ServiceTrain;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Server;

public interface IServerTrain : IServiceTrain<ServerQuery, ServerAnswer>;
