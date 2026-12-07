using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.ContractSchema.Widgets.Tracker.Sessions.Junctions;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>Names the topic of <c>Subscription.sessionChanged</c>, for a caller who has joined the session; it refuses anyone else, on subscribe and at every re-check.</summary>
[TraxAuthorize]
public sealed class SessionTopicTrain : ServiceTrain<SessionTopicQuery, string>, ISessionTopicTrain
{
    protected override Task<Either<Exception, string>> Junctions() =>
        Chain<SessionTopicJunction>().Resolve();
}
