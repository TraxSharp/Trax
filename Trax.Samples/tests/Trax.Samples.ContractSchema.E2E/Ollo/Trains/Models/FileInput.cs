namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record FileInput
{
    public required string IdempotencyKey { get; init; }

    public required string How { get; init; }

    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FilingKind Kind { get; init; }

    /// <summary>Exactly one of ref (acme/Widgets#230) and repository (acme/Widgets), as the offer's target says.</summary>
    public string? Ref { get; init; }

    public string? Repository { get; init; }

    public string? Title { get; init; }

    public required string Text { get; init; }

    public required string Meeting { get; init; }

    public required string Date { get; init; }
}
