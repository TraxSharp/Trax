using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

public interface ITrackerServerTrain : IServiceTrain<TrackerNothing, TrackerServer>;
