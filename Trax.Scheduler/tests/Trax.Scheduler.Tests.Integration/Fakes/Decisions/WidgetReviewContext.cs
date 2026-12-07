namespace Trax.Scheduler.Tests.Integration.Fakes.Decisions;

/// <summary>A widget request: the note its decision judges.</summary>
public sealed record WidgetReviewContext
{
    public string Note { get; init; } = "";
}
