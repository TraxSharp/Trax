using Trax.Core.Decisions;

namespace Trax.Scheduler.Tests.Integration.Fakes.Decisions;

/// <summary>The yes or no question <see cref="WidgetRushMachine"/> asks about a request's note.</summary>
[Asks(
    "Does this widget request need an answer today?",
    Key = "widget-rush",
    Yes = "The note names a deadline today.",
    No = "The note can wait."
)]
public sealed record WidgetRush;
