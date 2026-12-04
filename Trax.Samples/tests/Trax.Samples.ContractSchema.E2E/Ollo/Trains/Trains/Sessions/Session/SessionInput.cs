namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Sessions.Session;

/// <summary>The arguments of Query.session.</summary>
public record SessionInput
{
    public required string Id { get; init; }
}
