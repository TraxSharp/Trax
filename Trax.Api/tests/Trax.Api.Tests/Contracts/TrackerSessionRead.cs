namespace Trax.Api.Tests.Contracts;

public sealed record TrackerSessionRead
{
    public required string Id { get; init; }
}
