using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

[TraxAuthorize]
public sealed class TrackerBrokenItemTrain
    : ServiceTrain<TrackerBrokenItemQuery, TrackerBrokenItem>,
        ITrackerBrokenItemTrain
{
    protected override Task<Either<Exception, TrackerBrokenItem>> Junctions() =>
        Chain<TrackerJunction<TrackerBrokenItemQuery, TrackerBrokenItem>>().Resolve();
}
