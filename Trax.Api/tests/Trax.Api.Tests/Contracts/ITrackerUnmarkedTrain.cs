using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

public interface ITrackerUnmarkedTrain : IServiceTrain<TrackerUnmarkedQuery, TrackerServer>;
