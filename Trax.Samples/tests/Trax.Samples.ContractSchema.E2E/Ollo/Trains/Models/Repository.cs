namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Repository
{
    public required string Owner { get; init; }

    public required string Repo { get; init; }

    /// <summary>Names people say for it.</summary>
    public required global::System.Collections.Generic.IReadOnlyList<string> Spoken { get; init; }
}
