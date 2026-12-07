namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Brief
{
    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.BriefItem> Items { get; init; }

    /// <summary>A repository the server couldn't read, in the server's words.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<string> Errors { get; init; }
}
