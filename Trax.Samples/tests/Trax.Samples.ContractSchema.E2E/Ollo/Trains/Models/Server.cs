namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Server
{
    public required string Name { get; init; }

    /// <summary>2 for this file.</summary>
    public required int Version { get; init; }

    /// <summary>Optional parts the server has: questions, brief, filing, sessions. A part not listed is never called.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<string> Features { get; init; }
}
