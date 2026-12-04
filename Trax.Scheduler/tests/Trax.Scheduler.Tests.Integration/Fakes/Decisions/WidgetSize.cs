using Trax.Core.Decisions;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace Trax.Scheduler.Tests.Integration.Fakes.Decisions;

/// <summary>Where <see cref="WidgetRushMachine"/> scores a request's note, lowest first.</summary>
[Asks("How large is this widget order?", Key = "widget-size")]
public enum WidgetSize
{
    [Description("A handful of widgets.")]
    Few,

    [Description("A few boxes of widgets.")]
    Some,

    [Description("A thousand widgets or more.")]
    Bulk,
}
