using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Server.Junctions;

/// <summary>Widgets serves version 1 of Tracker's protocol, with items, filing and sessions.</summary>
public sealed class DescribeServerJunction : Junction<ServerQuery, ServerAnswer>
{
    public override Task<ServerAnswer> Run(ServerQuery input) =>
        Task.FromResult(new ServerAnswer("Widgets", 1, ["items", "filing", "sessions"]));
}
