using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

[TraxAllowAnonymous]
public sealed class TrackerServerTrain
    : ServiceTrain<TrackerNothing, TrackerServer>,
        ITrackerServerTrain
{
    protected override Task<Either<Exception, TrackerServer>> Junctions() =>
        Chain<TrackerJunction<TrackerNothing, TrackerServer>>().Resolve();
}
