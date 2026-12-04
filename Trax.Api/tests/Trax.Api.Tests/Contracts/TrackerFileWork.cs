namespace Trax.Api.Tests.Contracts;

public sealed record TrackerFileWork
{
    public required string IdempotencyKey { get; init; }
    public required string Title { get; init; }
    public required TrackerItemKind Kind { get; init; }
}
