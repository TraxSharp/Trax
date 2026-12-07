namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record SessionSummary
{
    public required string Id { get; init; }

    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionShape Shape { get; init; }

    public required string Name { get; init; }

    public required global::System.Collections.Generic.IReadOnlyList<string> People { get; init; }

    public string? WaitsOn { get; init; }

    public string? Url { get; init; }

    /// <summary>What this caller may do now: JOIN, or nothing.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionAction> Actions { get; init; }
}
