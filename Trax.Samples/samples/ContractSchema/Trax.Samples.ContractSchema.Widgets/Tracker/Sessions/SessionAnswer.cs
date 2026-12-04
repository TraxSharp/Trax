namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>Tracker's <c>Session</c> type, as the caller sees it.</summary>
public sealed record SessionAnswer(
    string Id,
    string Name,
    string State,
    IReadOnlyList<string> People,
    IReadOnlyList<SessionAction> Actions
);
