namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record ContributeInput
{
    public required string IdempotencyKey { get; init; }

    public required string Session { get; init; }

    public required string Participant { get; init; }

    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ContributionKind Kind { get; init; }

    /// <summary>Null: the session as a whole.</summary>
    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.TargetRef? Target { get; init; }

    /// <summary>The person's own words, never the transcript.</summary>
    public string? Text { get; init; }

    /// <summary>For an ANSWER: one per part, in order.</summary>
    public global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.PartAnswer>? Answers { get; init; }
}
