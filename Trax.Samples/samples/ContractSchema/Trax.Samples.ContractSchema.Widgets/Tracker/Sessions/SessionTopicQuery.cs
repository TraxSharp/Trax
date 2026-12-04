namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>The arguments of <c>Subscription.sessionChanged</c>, for its topic train.</summary>
public sealed record SessionTopicQuery
{
    public required string Id { get; init; }
}
