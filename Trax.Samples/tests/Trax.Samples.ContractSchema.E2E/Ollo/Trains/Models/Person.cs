namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record Person
{
    public required string Login { get; init; }

    public string? Name { get; init; }
}
