using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

/// <summary>Files work for anyone, signed in or not.</summary>
[TraxAllowAnonymous]
public sealed class TrackerOpenFileWorkTrain
    : ServiceTrain<TrackerFileWork, TrackerFiled>,
        ITrackerOpenFileWorkTrain
{
    protected override Task<Either<Exception, TrackerFiled>> Junctions() =>
        Chain<TrackerJunction<TrackerFileWork, TrackerFiled>>().Resolve();
}
