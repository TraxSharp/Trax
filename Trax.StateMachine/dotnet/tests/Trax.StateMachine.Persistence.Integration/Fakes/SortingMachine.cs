using System.Text.Json.Nodes;

namespace Trax.StateMachine.Persistence.Integration.Fakes;

/// <summary>
/// A C# machine whose <c>Sorting</c> state decides <see cref="SortVerdict"/> about the parcel's label. The assembly
/// scan builds it with its parameterless constructor, which declares no decision, so the hosts that scan this assembly
/// serve none; a test that wants the decision registers <c>new SortingMachine(decides: true)</c> itself.
/// </summary>
public sealed class SortingMachine : Machine<SortingState, SortingTrigger>
{
    public const string MachineId = "parcel-sorting";

    private readonly bool _decides;

    public SortingMachine()
        : this(decides: false) { }

    public SortingMachine(bool decides) => _decides = decides;

    protected override void Configure(IMachineBuilder<SortingState, SortingTrigger> m)
    {
        m.Id(MachineId).StartsAt(SortingState.Arrived, () => new JsonObject { ["label"] = "" });
        m.In(SortingState.Arrived).On(SortingTrigger.Sort).To(SortingState.Sorting);
        if (!_decides)
            return;

        m.Decides<SortVerdict>(
            SortingState.Sorting,
            d =>
                d.About((SortingContext c) => c.Label)
                    .On(SortVerdict.Widgets, SortingState.OnWidgets)
                    .On(SortVerdict.Other, SortingState.OnOther)
                    .Unsure(SortingState.Unsure)
                    .Failed(SortingState.Stuck)
                    .Cancelled(SortingState.Stuck)
        );
    }
}
