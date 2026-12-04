namespace Trax.Api.Tests.Contracts;

public sealed record TrackerItem(
    TrackerItemKind Kind,
    string Title,
    IReadOnlyList<TrackerNote> Notes
);
