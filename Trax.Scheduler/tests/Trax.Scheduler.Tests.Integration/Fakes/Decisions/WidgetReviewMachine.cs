using System.Text.Json.Nodes;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;

namespace Trax.Scheduler.Tests.Integration.Fakes.Decisions;

/// <summary>
/// A machine written in C# whose <c>Reviewing</c> state decides <see cref="WidgetVerdict"/> about the request's note:
/// <c>New</c> --Review--> <c>Reviewing</c>, then <c>Kept</c> or <c>Dropped</c> on the answer, <c>Unsure</c> when the
/// decider is not sure, <c>Stuck</c> when the decision fails and <c>CalledOff</c> when it is cancelled.
/// </summary>
/// <remarks>
/// The assembly scan registers it with its parameterless constructor, which declares no decision, so the other hosts
/// in this assembly serve no decision. A test that wants the decision registers <c>new WidgetReviewMachine(true)</c>
/// itself, before <c>AddStateMachines</c>.
/// </remarks>
public sealed class WidgetReviewMachine : Machine<WidgetReviewState, WidgetReviewTrigger>
{
    public const string MachineId = "widget-review";

    private readonly bool _decides;

    public WidgetReviewMachine()
        : this(decides: false) { }

    public WidgetReviewMachine(bool decides) => _decides = decides;

    protected override void Configure(IMachineBuilder<WidgetReviewState, WidgetReviewTrigger> m)
    {
        m.Id(MachineId)
            .Version(1)
            .StartsAt(WidgetReviewState.New, () => new JsonObject { ["note"] = "" });
        m.In(WidgetReviewState.New).On(WidgetReviewTrigger.Review).To(WidgetReviewState.Reviewing);
        if (!_decides)
            return;

        m.Decides<WidgetVerdict>(
            WidgetReviewState.Reviewing,
            d =>
                d.About((WidgetReviewContext c) => c.Note)
                    .On(WidgetVerdict.Keep, WidgetReviewState.Kept)
                    .On(WidgetVerdict.Drop, WidgetReviewState.Dropped)
                    .Unsure(WidgetReviewState.Unsure)
                    .Failed(WidgetReviewState.Stuck)
                    .Cancelled(WidgetReviewState.CalledOff)
        );
    }
}
