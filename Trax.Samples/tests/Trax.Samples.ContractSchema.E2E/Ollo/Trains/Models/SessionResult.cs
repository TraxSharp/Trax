namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record SessionResult
{
    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session? Session { get; init; }

    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Problem? Problem { get; init; }
}
