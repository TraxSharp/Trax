using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

[TraxAuthorize]
public sealed class TrackerSessionTrain
    : ServiceTrain<TrackerSessionRead, TrackerSession>,
        ITrackerSessionTrain
{
    protected override Task<Either<Exception, TrackerSession>> Junctions() =>
        Chain<TrackerJunction<TrackerSessionRead, TrackerSession>>().Resolve();
}
