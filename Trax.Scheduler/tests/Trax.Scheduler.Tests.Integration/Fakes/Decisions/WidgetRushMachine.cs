using System.Text.Json.Nodes;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;

namespace Trax.Scheduler.Tests.Integration.Fakes.Decisions;

/// <summary>
/// A machine written in C# with a yes or no decision and a score: <c>New</c> --Rush--> <c>Rushing</c>, which decides
/// <see cref="WidgetRush"/> about the request's note (a yes is taken only at 0.8 or more), and <c>New</c> --Size-->
/// <c>Sizing</c>, which scores it on <see cref="WidgetSize"/>, a few or some widgets both small, with a floor of 0.9 on
/// its recorded accuracy.
/// </summary>
/// <remarks>
/// The assembly scan registers it with its parameterless constructor, which declares no decision, so the other hosts
/// in this assembly serve none. A test that wants the decisions registers <c>new WidgetRushMachine(true)</c> itself,
/// before <c>AddStateMachines</c>.
/// </remarks>
public sealed class WidgetRushMachine : Machine<WidgetRushState, WidgetRushTrigger>
{
    public const string MachineId = "widget-rush";

    private readonly bool _decides;

    public WidgetRushMachine()
        : this(decides: false) { }

    public WidgetRushMachine(bool decides) => _decides = decides;

    protected override void Configure(IMachineBuilder<WidgetRushState, WidgetRushTrigger> m)
    {
        m.Id(MachineId)
            .Version(1)
            .StartsAt(WidgetRushState.New, () => new JsonObject { ["note"] = "" });
        m.In(WidgetRushState.New)
            .On(WidgetRushTrigger.Rush)
            .To(WidgetRushState.Rushing)
            .On(WidgetRushTrigger.Size)
            .To(WidgetRushState.Sizing);
        if (!_decides)
            return;

        m.DecidesYesNo<WidgetRush>(
            WidgetRushState.Rushing,
            d =>
                d.About((WidgetReviewContext c) => c.Note)
                    .On(YesNo.Yes, WidgetRushState.Rushed)
                    .On(YesNo.No, WidgetRushState.Waits)
                    .AtLeast(YesNo.Yes, 0.8)
                    .Unsure(WidgetRushState.Unsure)
                    .Failed(WidgetRushState.Stuck)
                    .Cancelled(WidgetRushState.CalledOff)
        );
        m.DecidesScore<WidgetSize>(
            WidgetRushState.Sizing,
            d =>
                d.About((WidgetReviewContext c) => c.Note)
                    .On([WidgetSize.Few, WidgetSize.Some], WidgetRushState.Small)
                    .On(WidgetSize.Bulk, WidgetRushState.Bulk)
                    .EvalAtLeast(0.9)
                    .Unsure(WidgetRushState.Unsure)
                    .Failed(WidgetRushState.Stuck)
                    .Cancelled(WidgetRushState.CalledOff)
        );
    }
}
