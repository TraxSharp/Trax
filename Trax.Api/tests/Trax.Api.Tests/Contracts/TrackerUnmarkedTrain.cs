using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

public sealed class TrackerUnmarkedTrain
    : ServiceTrain<TrackerUnmarkedQuery, TrackerServer>,
        ITrackerUnmarkedTrain
{
    protected override Task<Either<Exception, TrackerServer>> Junctions() =>
        Chain<TrackerJunction<TrackerUnmarkedQuery, TrackerServer>>().Resolve();
}
