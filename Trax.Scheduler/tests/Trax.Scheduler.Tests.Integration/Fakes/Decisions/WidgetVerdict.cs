using Trax.Core.Decisions;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace Trax.Scheduler.Tests.Integration.Fakes.Decisions;

/// <summary>What <see cref="WidgetReviewMachine"/> decides about a widget request, judged on its note alone.</summary>
[Asks("Should this widget request be kept?", Key = "widget-keep")]
public enum WidgetVerdict
{
    [Description("The request names a widget Acme sells and says what it is for.")]
    Keep,

    [Description("The request is empty, a duplicate, or not about a widget.")]
    Drop,
}
