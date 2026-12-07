using Trax.Effect.Services.ServiceTrain;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

public interface ISessionTrain : IServiceTrain<SessionQuery, SessionAnswer?>;
