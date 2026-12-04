using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

/// <summary>Names the topic of a session, for a caller the admin policy admits.</summary>
[TraxAuthorize("AdminPolicy")]
public sealed class TrackerSessionTopicTrain
    : ServiceTrain<TrackerSessionTopic, string>,
        ITrackerSessionTopicTrain
{
    protected override Task<Either<Exception, string>> Junctions() =>
        Chain<TrackerJunction<TrackerSessionTopic, string>>().Resolve();
}
