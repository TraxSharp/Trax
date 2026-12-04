using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

[TraxAuthorize]
public sealed class TrackerFileWorkTrain
    : ServiceTrain<TrackerFileWork, TrackerFiled>,
        ITrackerFileWorkTrain
{
    protected override Task<Either<Exception, TrackerFiled>> Junctions() =>
        Chain<TrackerJunction<TrackerFileWork, TrackerFiled>>().Resolve();
}
