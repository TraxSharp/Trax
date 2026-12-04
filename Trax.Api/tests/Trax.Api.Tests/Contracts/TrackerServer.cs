namespace Trax.Api.Tests.Contracts;

public sealed record TrackerServer(string Name, int Version, IReadOnlyList<string> Features);
