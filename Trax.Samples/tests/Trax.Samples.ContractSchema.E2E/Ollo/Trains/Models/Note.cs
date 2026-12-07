namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Note
{
    public required string Label { get; init; }

    public required string Text { get; init; }

    public string? Url { get; init; }
}
