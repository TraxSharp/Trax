namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>The arguments of <c>Query.session</c>, and of <c>Subscription.sessionChanged</c>, which it answers.</summary>
public sealed record SessionQuery
{
    public required string Id { get; init; }
}
