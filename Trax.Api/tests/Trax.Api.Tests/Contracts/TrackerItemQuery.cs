namespace Trax.Api.Tests.Contracts;

public sealed record TrackerItemQuery
{
    public required string Owner { get; init; }
    public required string Repo { get; init; }
    public required int Number { get; init; }
}
