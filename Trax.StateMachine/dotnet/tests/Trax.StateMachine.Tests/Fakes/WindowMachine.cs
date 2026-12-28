using System.Text.Json.Nodes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.Fakes;

/// <summary>
/// A guard that reads the time of the move: <c>SendReturn</c> moves a delivered order to Returning within 30 days of
/// its <c>deliveredAt</c>, and is refused after with "The return window has closed.". Its exported IR is the committed
/// <c>machines/window/window.ir.json</c>, so the kit pins that every engine reads the same time the same way.
/// </summary>
public static class WindowMachine
{
    public const string Closed = "The return window has closed.";

    public sealed record WindowContext
    {
        public string DeliveredAt { get; init; } = "";
    }

    public static readonly BuiltMachine<WindowState, WindowTrigger> Built = Build();

    private static BuiltMachine<WindowState, WindowTrigger> Build()
    {
        var m = new MachineBuilder<WindowState, WindowTrigger>();
        m.Id("window")
            .Version(1)
            .StartsAt(
                WindowState.Delivered,
                () => new JsonObject { ["deliveredAt"] = "2026-11-20T12:00:00Z" }
            );

        m.In(WindowState.Delivered)
            .Context<WindowContext>()
            .On(WindowTrigger.SendReturn)
            .When(Field((WindowContext c) => c.DeliveredAt).Within(TimeSpan.FromDays(30)))
            .Because(Closed)
            .To(WindowState.Returning);

        m.In(WindowState.Returning).Context<WindowContext>();

        return m.Build();
    }
}
