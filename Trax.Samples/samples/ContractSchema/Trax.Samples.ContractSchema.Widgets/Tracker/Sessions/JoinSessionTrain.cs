using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.ContractSchema.Widgets.Tracker.Sessions.Junctions;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>Answers <c>Mutation.joinSession</c>: joins the caller and tells the session's subscribers.</summary>
[TraxAuthorize]
public sealed class JoinSessionTrain : ServiceTrain<JoinInput, SessionAnswer>, IJoinSessionTrain
{
    protected override Task<Either<Exception, SessionAnswer>> Junctions() =>
        Chain<JoinSessionJunction>().Resolve();
}
