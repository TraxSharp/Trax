using System.Text.Json.Nodes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.Fakes;

/// <summary>
/// A guard that reads a lookup: <c>SendReturn</c> moves within 30 days of the delivery time the server's
/// <c>deliveredAt</c> lookup gives for the move. The order's delivery is not in the return's context, so only the
/// server, which runs the lookup, decides. Its exported IR is the committed <c>machines/lookup/lookup.ir.json</c>.
/// </summary>
public static class LookupMachine
{
    public const string Closed = "The return window has closed.";

    public static readonly BuiltMachine<WindowState, WindowTrigger> Built = Build();

    private static BuiltMachine<WindowState, WindowTrigger> Build()
    {
        var m = new MachineBuilder<WindowState, WindowTrigger>();
        m.Id("lookup")
            .Version(1)
            .StartsAt(WindowState.Delivered, () => new JsonObject())
            .Lookup<DeliveredAtLookup>("deliveredAt");

        m.In(WindowState.Delivered)
            .Context()
            .On(WindowTrigger.SendReturn)
            .When(Lookup("deliveredAt").Within(TimeSpan.FromDays(30)))
            .Because(Closed)
            .To(WindowState.Returning);

        m.In(WindowState.Returning).Context();

        return m.Build();
    }
}
