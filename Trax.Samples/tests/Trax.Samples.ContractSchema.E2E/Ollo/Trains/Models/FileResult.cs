namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record FileResult
{
    public string? Url { get; init; }

    public string? Title { get; init; }

    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Problem? Problem { get; init; }
}
