using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

[TraxAuthorize]
public sealed class TrackerItemTrain
    : ServiceTrain<TrackerItemQuery, TrackerItem>,
        ITrackerItemTrain
{
    protected override Task<Either<Exception, TrackerItem>> Junctions() =>
        Chain<TrackerJunction<TrackerItemQuery, TrackerItem>>().Resolve();
}
