namespace Trax.Samples.ContractSchema.E2E.Fixtures;

public sealed record ServerView(string Name, int Version, IReadOnlyList<string> Features);
