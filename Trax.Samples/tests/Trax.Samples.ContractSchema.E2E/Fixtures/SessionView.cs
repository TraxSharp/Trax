namespace Trax.Samples.ContractSchema.E2E.Fixtures;

public sealed record SessionView(
    string Id,
    string? Name,
    string State,
    IReadOnlyList<string> People,
    IReadOnlyList<string> Actions
);
