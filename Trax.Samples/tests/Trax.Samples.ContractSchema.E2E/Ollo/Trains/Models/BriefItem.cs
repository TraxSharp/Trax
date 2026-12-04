namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record BriefItem
{
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.BriefKind Kind { get; init; }

    public required string Owner { get; init; }

    public required string Repo { get; init; }

    public int? Number { get; init; }

    public required string Title { get; init; }

    public required string Why { get; init; }

    public string? Url { get; init; }

    public string? At { get; init; }
}
