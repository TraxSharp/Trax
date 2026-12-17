namespace ShopfrontPlain.Runs;

// A run as staff list it.
public sealed record RunRow(
    Guid Id,
    string Name,
    string State,
    string? FailureStep,
    string? FailureReason,
    bool CanResume,
    DateTime CreatedAt
)
{
    public static RunRow From(Run r) =>
        new(
            r.Id,
            r.Name,
            r.State.ToString(),
            r.FailureStep,
            r.FailureReason,
            r.State == RunState.Failed && r.Checkpoint is not null,
            r.CreatedAt
        );
}
