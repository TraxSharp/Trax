using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// The website's copy of the checkout recordings (Trax.Website/src/data/order-recordings.json): the
// machine's code and the workflow's verbatim, the lines the player lights, the steps it shows, and
// each recording with its long idle stretches shortened and its workflow slowed down (Slow).
internal static class WebsiteCopy
{
    public const string MachineFile = "Shopfront.Core/Machines/Checkout/CheckoutMachine.cs";
    public const string TrainFile = "Shopfront.Core/Trains/PlaceOrder/PlaceOrderTrain.cs";

    // The workflow's steps the player shows, in the order the workflow runs them.
    public static readonly IReadOnlyList<string> Steps =
    [
        "PriceCartJunction",
        "AssessRiskJunction",
        "ReserveStockJunction",
        "TakePaymentJunction",
        "ConfirmOrderJunction",
    ];

    // A stretch with nothing happening longer than this is shortened to CompressedGap.
    private const long IdleMs = 4000;
    private const long CompressedGap = 1500;

    // How long a step of the workflow is shown running at least, and the pause before the next.
    private const long StepShown = 650;
    private const long StepGap = 150;

    public static async Task<JsonObject> Build(IReadOnlyList<JsonObject> recordings)
    {
        var machine = await ShopFile("CheckoutMachine.cs.txt").ConfigureAwait(false);
        var train = await ShopFile("PlaceOrderTrain.cs.txt").ConfigureAwait(false);

        return new JsonObject
        {
            ["recordedAt"] = recordings[0]["startedAt"]?.DeepClone(),
            ["source"] = new JsonObject { ["file"] = MachineFile, ["code"] = machine },
            ["lines"] = Lines(machine),
            ["train"] = new JsonObject
            {
                ["name"] = "PlaceOrderTrain",
                ["steps"] = new JsonArray([.. Steps.Select(s => (JsonNode)s)]),
                ["source"] = new JsonObject { ["file"] = TrainFile, ["code"] = train },
            },
            ["scenarios"] = new JsonArray([.. recordings.Select(r => (JsonNode)Scenario(r))]),
        };
    }

    private static JsonObject Scenario(JsonObject recording)
    {
        var copy = new JsonObject();
        foreach (
            var name in new[]
            {
                "key",
                "title",
                "caption",
                "end",
                "cart",
                "injected",
                "orders",
                "decision",
            }
        )
            copy[name] = recording[name]?.DeepClone();
        copy["recordedAt"] = recording["startedAt"]?.DeepClone();
        var (events, slowed) = Slow(Compress(recording["events"].NotNull().AsArray()));
        copy["events"] = events;
        copy["slowed"] = slowed;
        return copy;
    }

    // The workflow runs in a few milliseconds, too fast to watch. The steps the page shows are
    // spread out: each one's start and end are at least StepShown apart, and StepGap after the
    // step before; every other event between them is placed in proportion, and every event after
    // them moves on by what was added. The order of events is kept. slowed says how long the workflow really took and
    // how long it is shown for, so the page can say it is slowed down.
    private static (JsonArray Events, JsonObject? Slowed) Slow(JsonArray events)
    {
        var steps = events
            .Select(e => e.NotNull().AsObject())
            .Where(e =>
                string.Equals(e["kind"]?.GetValue<string>(), "junction", StringComparison.Ordinal)
                && Steps.Contains(e["step"]?.GetValue<string>() ?? "", StringComparer.Ordinal)
            )
            .ToList();
        if (steps.Count == 0)
            return (events, null);

        var real = steps.Select(e => e["t"].NotNull().GetValue<long>()).ToList();
        var shown = new List<long> { real[0] };
        for (var i = 1; i < steps.Count; i++)
        {
            var starts = string.Equals(
                steps[i]["status"]?.GetValue<string>(),
                "running",
                StringComparison.Ordinal
            );
            shown.Add(shown[i - 1] + Math.Max(real[i] - real[i - 1], starts ? StepGap : StepShown));
        }

        long Map(long t)
        {
            if (t <= real[0])
                return t;
            var i = real.FindLastIndex(r => r <= t);
            if (i == real.Count - 1)
                return t + shown[^1] - real[^1];
            var span = real[i + 1] - real[i];
            return span == 0
                ? shown[i]
                : shown[i] + (t - real[i]) * (shown[i + 1] - shown[i]) / span;
        }

        var moved = new List<(long T, JsonObject Event)>();
        foreach (var e in events)
        {
            var copy = e.NotNull().DeepClone().AsObject();
            var index = steps.FindIndex(step => ReferenceEquals(step, e));
            var t = index >= 0 ? shown[index] : Map(copy["t"].NotNull().GetValue<long>());
            copy["t"] = t;
            moved.Add((t, copy));
        }
        return (
            new JsonArray([.. moved.OrderBy(m => m.T).Select(m => (JsonNode)m.Event)]),
            new JsonObject { ["realMs"] = real[^1] - real[0], ["shownMs"] = shown[^1] - shown[0] }
        );
    }

    // Shortens every idle stretch past IdleMs to CompressedGap, marking the event after it with
    // gap, the milliseconds taken out.
    internal static JsonArray Compress(JsonArray events)
    {
        long shift = 0;
        long? previous = null;
        var output = new JsonArray();
        foreach (var e in events)
        {
            var copy = e.NotNull().DeepClone().AsObject();
            var real = copy["t"].NotNull().GetValue<long>();
            if (previous is { } before && real - before > IdleMs)
            {
                var removed = real - before - CompressedGap;
                shift += removed;
                copy["gap"] = removed;
            }
            copy["t"] = real - shift;
            previous = real;
            output.Add(copy);
        }
        return output;
    }

    // The line to light for each part of the machine, 1-based. state:<State> is its m.In line, and
    // an end the line that sends the checkout there; event:<operation> is the trigger's .On line;
    // invoke the .Invokes line, outcome:done and outcome:failed Placing's.
    private static JsonObject Lines(string code)
    {
        var lines = code.Split('\n');
        int Find(string needle)
        {
            var index = Array.FindIndex(lines, l => l.Contains(needle, StringComparison.Ordinal));
            return index < 0
                ? throw new InvalidOperationException(
                    $"CheckoutMachine.cs has no line with {needle}"
                )
                : index + 1;
        }
        var found = new JsonObject();
        foreach (var state in new[] { "Cart", "Address", "Payment", "Placing" })
            found[$"state:{state}"] = Find($"m.In(CheckoutState.{state})");
        found["state:Placed"] =
            Array.FindIndex(
                lines,
                l => string.Equals(l.Trim(), "CheckoutState.Placed,", StringComparison.Ordinal)
            ) + 1;
        found["state:Failed"] = Find(".OnFailed(CheckoutState.Failed)");
        found["event:start"] = Find(".Start<CheckoutStart>");
        foreach (var trigger in new[] { "SetLines", "SetAddress", "ChoosePayment", "PlaceOrder" })
            found[$"event:{char.ToLowerInvariant(trigger[0])}{trigger[1..]}"] = Find(
                $".On(CheckoutTrigger.{trigger})"
            );
        found["invoke"] = Find(".Invokes<IPlaceOrderTrain");
        found["outcome:done"] = Find(".OnDone(");
        found["outcome:failed"] = Find(".OnFailed(");
        return found;
    }

    internal static Task<string> ShopFile(string file) =>
        File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "shop", file));
}
