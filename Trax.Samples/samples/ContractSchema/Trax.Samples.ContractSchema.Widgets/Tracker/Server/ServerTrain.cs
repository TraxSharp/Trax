using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.ContractSchema.Widgets.Tracker.Server.Junctions;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Server;

/// <summary>
/// Answers <c>Query.server</c>, Tracker's discovery field, which needs no sign-in.
/// </summary>
[TraxAllowAnonymous]
public sealed class ServerTrain : ServiceTrain<ServerQuery, ServerAnswer>, IServerTrain
{
    protected override Task<Either<Exception, ServerAnswer>> Junctions() =>
        Chain<DescribeServerJunction>().Resolve();
}
