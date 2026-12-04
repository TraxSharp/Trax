namespace Trax.Api.Tests.Contracts;

public sealed record TrackerBrokenItemQuery
{
    public required string Owner { get; init; }
    public required string Repo { get; init; }
    public required int Number { get; init; }
}
