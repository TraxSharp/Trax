namespace ShopfrontPlain.Runs;

public sealed record RunStepDto(
    string Name,
    string State,
    DateTime StartedAt,
    DateTime? EndedAt,
    string? FailureClass
);
