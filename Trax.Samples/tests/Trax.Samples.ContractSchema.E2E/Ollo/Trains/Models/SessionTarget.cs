namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record SessionTarget
{
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.TargetType Type { get; init; }

    public required string Id { get; init; }

    public required string Title { get; init; }

    /// <summary>The thread's last comment, the section's text (cut by the server), the question's detail.</summary>
    public required string Text { get; init; }

    /// <summary>open, or the server's word for settled.</summary>
    public required string State { get; init; }

    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Option> Options { get; init; }

    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.QuestionPart> Parts { get; init; }
}
