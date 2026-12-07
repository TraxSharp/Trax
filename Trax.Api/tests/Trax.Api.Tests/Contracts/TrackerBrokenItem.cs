namespace Trax.Api.Tests.Contracts;

/// <summary>An item answer missing the schema's non-null <c>kind</c>.</summary>
public sealed record TrackerBrokenItem(string Title, IReadOnlyList<TrackerNote> Notes);
