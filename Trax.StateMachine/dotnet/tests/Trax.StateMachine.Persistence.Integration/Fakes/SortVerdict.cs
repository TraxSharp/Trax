using Trax.Core.Decisions;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace Trax.StateMachine.Persistence.Integration.Fakes;

/// <summary>What <see cref="SortingMachine"/> decides about a parcel's label.</summary>
[Asks("Which shelf does this parcel go on?", Key = "parcel-shelf")]
public enum SortVerdict
{
    [Description("The label names a widget order from Acme.")]
    Widgets,

    [Description("The label names anything else.")]
    Other,
}
