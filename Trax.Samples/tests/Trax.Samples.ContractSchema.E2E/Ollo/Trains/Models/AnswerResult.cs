namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record AnswerResult
{
    /// <summary>ANSWERED, or STALE when the question changed or was answered meanwhile (Ollo reads the item again).</summary>
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SendOutcome Outcome { get; init; }

    public global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Problem? Problem { get; init; }
}
