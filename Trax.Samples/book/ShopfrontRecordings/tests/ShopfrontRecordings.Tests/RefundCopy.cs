using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// The website's copy of the refund recording (Trax.Website/src/data/refund-recordings.json), in
// the shape its player reads: the workflow's source, and one recording of events, each with `t`,
// the milliseconds since the return was sent. The events are rebuilt from what the hub wrote
// down: an attempt appears when it started, each step when it started and ended, and an
// attempt's decisions when it ended. Execution ids are numbered from 1041 in the order the
// attempts ran, so the page shows the same ids whatever the run's were. The steps run in a few
// milliseconds, too fast to watch, so the time before each is stretched, and the waits before the
// first attempt and the retries are shortened (Slow).
internal static class RefundCopy
{
    public const string TrainFile = "Shopfront.Core/Trains/RefundReturn/RefundReturnTrain.cs";
    public const string Key = "refund-mug-pay-then-email";

    // How long a step is shown running at least, how long the model is shown thinking, and the
    // pause before any other step.
    private const long StepShown = 600;
    private const long ModelShown = 900;
    private const long StepGap = 150;

    // The scheduler waits longer before each retry. A wait longer than LongWait is shown as
    // ShownWait, so the page does not sit still.
    private const long LongWait = 6000;
    private const long ShownWait = 5000;

    // The wait before the first attempt, while the scheduler picks the job up, is shown as this.
    private const long FirstWait = 1200;

    public static async Task<JsonObject> Build(JsonObject recording)
    {
        var train = await WebsiteCopy.ShopFile("RefundReturnTrain.cs.txt").ConfigureAwait(false);
        var startedAt = DateTimeOffset.Parse(
            recording["startedAt"].NotNull().GetValue<string>(),
            System.Globalization.CultureInfo.InvariantCulture
        );
        var events = Events(recording, startedAt);

        return new JsonObject
        {
            ["recordedAt"] = recording["startedAt"]?.DeepClone(),
            ["refunds"] = recording["refunds"]?.DeepClone(),
            ["sources"] = new JsonObject
            {
                ["REFUND"] = new JsonObject { ["file"] = TrainFile, ["code"] = train },
            },
            ["recordings"] = new JsonArray(
                new JsonObject
                {
                    ["key"] = Key,
                    ["scenario"] = "REFUND",
                    ["orderId"] = "mug",
                    ["paid"] = recording["paid"]?.DeepClone(),
                    ["reason"] = recording["reason"]?.DeepClone(),
                    ["crashOnce"] = true,
                    ["crashWhile"] = "PAYING_THEN_EMAILING",
                    ["fork"] = "none",
                    ["events"] = Slow(events),
                }
            ),
        };
    }

    private static List<JsonObject> Events(JsonObject recording, DateTimeOffset startedAt)
    {
        var ids = new Dictionary<long, long>();
        long Id(long real) => ids.TryGetValue(real, out var id) ? id : ids[real] = 1041 + ids.Count;
        long Ms(JsonNode? at) =>
            at is null
                ? 0
                : (long)
                    (
                        DateTimeOffset.Parse(
                            at.GetValue<string>(),
                            System.Globalization.CultureInfo.InvariantCulture
                        ) - startedAt
                    ).TotalMilliseconds;

        var attempts = recording["attempts"].NotNull().AsArray();
        foreach (var a in attempts)
            Id(a.NotNull()["row"].NotNull()["id"].NotNull().GetValue<long>());

        var events = new List<JsonObject>
        {
            new()
            {
                ["t"] = 0L,
                ["type"] = "started",
                ["run"] = new JsonObject
                {
                    ["trainName"] = recording["trainName"]?.DeepClone(),
                    ["armedCrash"] = "REFUND_TRACK",
                    ["maxRetries"] = recording["maxRetries"]?.DeepClone(),
                },
            },
        };
        for (var i = 0; i < attempts.Count; i++)
        {
            var attempt = attempts[i].NotNull().AsObject();
            var end = AttemptEvents(attempt, Id, Ms, events);
            if (i == 0)
                events.Add(Event(end + 1, "fork", ("at", "backoff")));
        }
        var last = events.Max(e => e["t"].NotNull().GetValue<long>());
        events.Add(Event(last + 1, "fork", ("at", "done")));
        events.Add(Event(last + 2, "end"));
        return events;
    }

    // One attempt's events: it appears, runs, each step starts and ends, it ends, and its
    // decisions are read. Returns when it ended.
    private static long AttemptEvents(
        JsonObject attempt,
        Func<long, long> id,
        Func<JsonNode?, long> ms,
        List<JsonObject> events
    )
    {
        var row = attempt["row"].NotNull();
        var attemptId = id(row["id"].NotNull().GetValue<long>());
        var start = ms(row["startTime"]);
        var end = ms(row["endTime"]);
        JsonObject Row(string state, bool ended) =>
            Pruned(
                ("id", attemptId),
                ("trainState", state),
                ("start", start),
                ("end", ended ? end : null),
                ("failureJunction", ended ? row["failureJunction"]?.GetValue<string>() : null)
            );

        events.Add(
            Event(start, "attempt", ("row", Row("PENDING", ended: false)), ("origin", "manifest"))
        );
        events.Add(Event(start, "row", ("row", Row("IN_PROGRESS", ended: false))));
        foreach (var s in attempt["steps"].NotNull().AsArray())
        {
            var step = s.NotNull();
            var kind = step["kind"].NotNull().GetValue<string>();
            var started = ms(step["startedAt"]);
            // A step that took under a millisecond ends a millisecond after it starts, so it is
            // shown running at all.
            var ended = Math.Max(
                step["endedAt"] is null ? started : ms(step["endedAt"]),
                started + 1
            );
            if (string.Equals(kind, "JUNCTION", StringComparison.Ordinal))
                events.Add(
                    Event(
                        started,
                        "step",
                        ("attemptId", attemptId),
                        ("step", Step(step, ms, ended: false))
                    )
                );
            events.Add(
                Event(
                    ended,
                    "step",
                    ("attemptId", attemptId),
                    ("step", Step(step, ms, ended: true))
                )
            );
        }
        events.Add(
            Event(
                end,
                "row",
                ("row", Row(row["trainState"].NotNull().GetValue<string>(), ended: true))
            )
        );
        events.Add(
            Event(end + 1, "journal", ("attemptId", attemptId), ("journal", Journal(attempt, id)))
        );
        return end + 1;
    }

    private static JsonObject Step(JsonNode step, Func<JsonNode?, long> ms, bool ended) =>
        Pruned(
            ("position", step["position"]?.GetValue<int>()),
            ("kind", step["kind"]?.GetValue<string>()),
            ("name", step["name"]?.GetValue<string>()),
            ("state", ended ? step["state"]?.GetValue<string>() : "IN_PROGRESS"),
            ("start", ms(step["startedAt"])),
            (
                "end",
                ended && step["endedAt"] is not null
                    ? Math.Max(ms(step["endedAt"]), ms(step["startedAt"]) + 1)
                    : null
            ),
            (
                "durationMs",
                ended && step["durationMs"] is { } d
                    ? (long)Math.Round(d.GetValue<double>(), MidpointRounding.AwayFromZero)
                    : null
            ),
            ("failureException", ended ? step["failureException"]?.GetValue<string>() : null),
            ("questionKey", step["questionKey"]?.GetValue<string>()),
            ("answer", step["answer"]?.GetValue<string>()),
            ("confidence", step["confidence"]?.GetValue<double>()),
            ("replayed", step["replayed"]?.GetValue<bool>() is true ? true : null)
        );

    // The attempt's decisions as the player's model panel reads them: each question as asked and
    // the answer the run acted on.
    private static JsonObject Journal(JsonObject attempt, Func<long, long> id)
    {
        var decisions = new JsonArray();
        foreach (var d in attempt["decisions"].NotNull().AsArray())
        {
            var decision = d.NotNull();
            decisions.Add(
                Pruned(
                    ("questionKey", decision["questionKey"]?.GetValue<string>()),
                    ("replayed", decision["replayed"]?.GetValue<bool>() is true ? true : null),
                    ("replayRefused", ReplayRefused(decision["replayRefused"])),
                    ("model", decision["model"]?.GetValue<string>()),
                    ("decider", decision["decider"]?.GetValue<string>()),
                    ("stateHash", decision["stateHash"]?.GetValue<string>()),
                    ("question", Parsed(decision["question"])),
                    ("answer", Parsed(decision["answer"]))
                )
            );
        }
        var of = attempt["replayDecisionsOf"]?.GetValue<long>();
        return Pruned(
            ("replayDecisionsOf", of is { } real ? id(real) : null),
            ("replayAbandoned", attempt["replayAbandoned"]?.GetValue<bool>() is true ? true : null),
            ("decisions", decisions)
        );
    }

    // The steps are spread out: before a step that runs, a pause of StepGap; it ends StepShown
    // after it started at least; a question is answered ModelShown after the step before it. Every
    // time is moved by what was added before it, so the order of events is kept.
    private static JsonArray Slow(List<JsonObject> events)
    {
        var needs = new SortedDictionary<long, long>();
        void Need(long t, long gap) => needs[t] = Math.Max(needs.GetValueOrDefault(t), gap);
        foreach (var e in events)
        {
            Need(e["t"].NotNull().GetValue<long>(), 0);
            if (e["step"] is not { } step)
                continue;
            var start = step["start"].NotNull().GetValue<long>();
            var junction = string.Equals(
                step["kind"]?.GetValue<string>(),
                "JUNCTION",
                StringComparison.Ordinal
            );
            var question = step["kind"]?.GetValue<string>() is "CHOICE" or "YES_NO" or "SCORE";
            Need(start, question ? ModelShown : StepGap);
            if (junction && step["end"] is { } end)
                Need(end.GetValue<long>(), StepShown);
        }
        var shown = new Dictionary<long, long>();
        long previousReal = 0,
            previousShown = 0;
        var firstAttempt = events
            .Where(e =>
                string.Equals(e["type"]?.GetValue<string>(), "attempt", StringComparison.Ordinal)
            )
            .Select(e => e["t"].NotNull().GetValue<long>())
            .DefaultIfEmpty(0)
            .First();
        foreach (var (t, gap) in needs)
        {
            var real = t - previousReal;
            var wait =
                t == firstAttempt ? Math.Min(real, FirstWait)
                : real > LongWait ? ShownWait
                : real;
            previousShown += Math.Max(wait, gap);
            previousReal = t;
            shown[t] = previousShown;
        }
        long Map(long t) => shown.TryGetValue(t, out var s) ? s : t;

        var output = new JsonArray();
        foreach (var e in events.OrderBy(e => e["t"].NotNull().GetValue<long>()))
        {
            var copy = e.DeepClone().AsObject();
            copy["t"] = Map(copy["t"].NotNull().GetValue<long>());
            foreach (var part in new[] { "step", "row" })
                if (copy[part] is JsonObject o)
                    foreach (var field in new[] { "start", "end" })
                        if (o[field] is { } value)
                            o[field] = Map(value.GetValue<long>());
            output.Add(copy);
        }
        return output;
    }

    private static JsonNode? Parsed(JsonNode? text) =>
        text?.GetValue<string>() is { Length: > 0 } json ? JsonNode.Parse(json) : null;

    private static string? ReplayRefused(JsonNode? value) =>
        value switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonValue v when v.TryGetValue<bool>(out var b) && b => "state changed",
            _ => null,
        };

    private static JsonObject Event(
        long t,
        string type,
        params (string Name, object? Value)[] fields
    )
    {
        var e = new JsonObject { ["t"] = t, ["type"] = type };
        foreach (var (name, value) in fields)
            e[name] = Node(value);
        return e;
    }

    private static JsonNode? Node(object? value) =>
        value switch
        {
            null => null,
            JsonNode node => node,
            string text => JsonValue.Create(text),
            bool flag => JsonValue.Create(flag),
            int number => JsonValue.Create(number),
            long number => JsonValue.Create(number),
            double number => JsonValue.Create(number),
            _ => throw new ArgumentException(
                $"No JSON for a {value.GetType().Name}.",
                nameof(value)
            ),
        };

    // An object without the fields that are null or false, as the player expects.
    private static JsonObject Pruned(params (string Name, object? Value)[] fields)
    {
        var o = new JsonObject();
        foreach (var (name, value) in fields)
            if (value is not (null or false))
                o[name] = Node(value);
        return o;
    }
}
