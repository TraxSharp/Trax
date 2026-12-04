using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.ContractSchema.Widgets.Tracker.Sessions.Junctions;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>Answers <c>Query.session</c>, and each event of <c>Subscription.sessionChanged</c>: the session as the caller sees it.</summary>
[TraxAuthorize]
public sealed class SessionTrain : ServiceTrain<SessionQuery, SessionAnswer?>, ISessionTrain
{
    protected override Task<Either<Exception, SessionAnswer?>> Junctions() =>
        Chain<ReadSessionJunction>().Resolve();
}
