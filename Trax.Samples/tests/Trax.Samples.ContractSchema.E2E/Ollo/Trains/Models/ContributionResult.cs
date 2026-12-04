namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record ContributionResult
{
    /// <summary>SENT, STALE (the target closed or changed: Ollo shows the session as it is now), or REFUSED (see problem).</summary>
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SendOutcome Outcome { get; init; }

    public string? Id { get; init; }

    public string? Url { get; init; }

    /// <summary>The session after this contribution, so Ollo needs no second read.</summary>
    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session? Session { get; init; }

    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Problem? Problem { get; init; }
}
