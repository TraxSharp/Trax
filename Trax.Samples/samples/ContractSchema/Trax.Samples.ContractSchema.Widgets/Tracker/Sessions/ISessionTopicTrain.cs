using Trax.Effect.Services.ServiceTrain;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

public interface ISessionTopicTrain : IServiceTrain<SessionTopicQuery, string>;
