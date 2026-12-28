namespace ShopfrontPlain.Runs;

// A run as its customer follows it: its state, its steps so far, and, when it was refused with a
// message for them, the message.
public sealed record RunDto(
    Guid RunId,
    string Name,
    string State,
    IReadOnlyList<RunStepDto> Steps,
    string? Failure
);
