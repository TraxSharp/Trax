namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Item
{
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ItemKind Kind { get; init; }

    public required string Title { get; init; }

    /// <summary>The server's own words.</summary>
    public string? State { get; init; }

    public string? Url { get; init; }

    /// <summary>Up to 20 are shown.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Note> Notes { get; init; }

    /// <summary>When a person waits to be asked something about the item. Feature `questions`.</summary>
    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Question? Question { get; init; }

    /// <summary>Live sessions on the item. Feature `sessions`.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionSummary> Sessions { get; init; }
}
