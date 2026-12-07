namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Question
{
    public required string Id { get; init; }

    public required string Asker { get; init; }

    public required string Text { get; init; }

    /// <summary>None: answered in words.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Option> Options { get; init; }

    /// <summary>Several things at once, answered together in this order.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.QuestionPart> Parts { get; init; }
}
