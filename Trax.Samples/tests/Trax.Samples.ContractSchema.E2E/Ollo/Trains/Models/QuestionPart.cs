namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record QuestionPart
{
    public required string Text { get; init; }

    public string? Header { get; init; }

    public required bool MultiSelect { get; init; }

    public required global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Option> Options { get; init; }
}
