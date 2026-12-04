namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record LeaveInput
{
    public required string IdempotencyKey { get; init; }

    public required string Session { get; init; }

    public required string Participant { get; init; }
}
