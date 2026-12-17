using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShopfrontRecordings;

// One recording of fulfilment crashing and resuming. A customer places an order through the
// checkout; the hub queues its fulfilment, and a worker, a process of its own, runs it: choose a
// box and get the courier's rates side by side, buy the label, store it at the checkpoint, pack.
// While it packs the recorder kills the worker. The hub fails the run once it has been stuck past
// the stale timeout, the worker is started again, and staff resume the run as the console does.
// Each step is timed by the start and duration the hub recorded for it.
internal sealed class FulfilmentTake
{
    public const string Train = "Shopfront.Trains.FulfilOrder.IFulfilOrderTrain";

    private static readonly TimeProvider Clock = TimeProvider.System;

    private static readonly CheckoutScenario Order = new(
        "fulfilment",
        "Fulfil an order",
        "",
        [new("MUG", 1)],
        CheckoutScenarios.Card,
        Presses: 1,
        End: "Placed"
    );

    private readonly Timeline _timeline = new(Clock);
    private readonly Operations _operations;
    private WorkerProcess? _worker;

    private FulfilmentTake(Operations operations) => _operations = operations;

    public static async Task<JsonObject> Record(
        Shop shop,
        PersistedDocuments documents,
        IReadOnlyDictionary<string, (string Name, decimal Price)> catalogue
    )
    {
        using var operations = await Operations.SignIn(shop.Hub, "lin").ConfigureAwait(false);
        var take = new FulfilmentTake(operations);
        try
        {
            await take.StartWorker().ConfigureAwait(false);
            await CheckoutTake.Record(shop, documents, Order, catalogue).ConfigureAwait(false);
            take._timeline.Add("placed", new JsonObject { ["total"] = catalogue["MUG"].Price });
            var (first, before) = await take.CrashWhilePacking().ConfigureAwait(false);
            var after = await take.Resume(first, before).ConfigureAwait(false);
            return new JsonObject
            {
                ["startedAt"] = take._timeline.StartedAt.ToString(
                    "O",
                    CultureInfo.InvariantCulture
                ),
                ["labelsBought"] = LabelsBought(before) + LabelsBought(after),
                ["events"] = take._timeline.Events(),
            };
        }
        finally
        {
            if (take._worker is not null)
                await take._worker.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task StartWorker()
    {
        _worker = await WorkerProcess.Start(Clock).ConfigureAwait(false);
        _timeline.Add("worker", new JsonObject { ["state"] = "started" });
    }

    // Waits for the worker to start packing, kills it, and waits for the hub to fail the run. The
    // run, and its graph as the hub holds it then.
    private async Task<(long Run, JsonElement Graph)> CrashWhilePacking()
    {
        var first = await NextRun(after: 0).ConfigureAwait(false);
        await Until(
                async () => Packing(await _operations.RunGraph(first).ConfigureAwait(false)),
                TimeSpan.FromSeconds(60),
                "the worker to start packing"
            )
            .ConfigureAwait(false);
        var worker = _worker ?? throw new InvalidOperationException("No worker is running.");
        await worker.Kill().ConfigureAwait(false);
        await worker.DisposeAsync().ConfigureAwait(false);
        _worker = null;
        var crashed = _timeline.Now;
        _timeline.Add(crashed, "worker", new JsonObject { ["state"] = "killed" });

        var failed = await Until(
                async () => Settled(await Run(first).ConfigureAwait(false), "FAILED"),
                TimeSpan.FromMinutes(4),
                "the hub to fail the run"
            )
            .ConfigureAwait(false);
        _timeline.Add(
            At(failed, "endTime"),
            "failed",
            new JsonObject
            {
                ["run"] = 1,
                ["reason"] = failed.GetProperty("failureReason").GetString(),
            }
        );
        var graph = await _operations.RunGraph(first).ConfigureAwait(false);
        Steps(1, graph, crashed);
        return (first, graph);
    }

    // Starts the worker again and resumes the failed run as staff do in the console. The resumed
    // run's graph once it completes.
    private async Task<JsonElement> Resume(long first, JsonElement before)
    {
        await StartWorker().ConfigureAwait(false);
        _timeline.Add(
            "resumable",
            new JsonObject
            {
                ["canResume"] = before.GetProperty("canResume").GetBoolean(),
                ["checkpointed"] = Checkpointed(before),
            }
        );
        _timeline.Add("request", new JsonObject { ["label"] = "Resume" });
        var resumed = await _operations.Resume(first).ConfigureAwait(false);
        _timeline.Add(
            "answer",
            new JsonObject
            {
                ["success"] = resumed.GetProperty("success").GetBoolean(),
                ["message"] = resumed.GetProperty("message").GetString(),
            }
        );

        var second = await NextRun(after: first).ConfigureAwait(false);
        var completed = await Until(
                async () => Settled(await Run(second).ConfigureAwait(false), "COMPLETED"),
                TimeSpan.FromSeconds(60),
                "the resumed run to complete"
            )
            .ConfigureAwait(false);
        var graph = await _operations.RunGraph(second).ConfigureAwait(false);
        Steps(2, graph, crashed: null);
        _timeline.Add(At(completed, "endTime"), "completed", new JsonObject { ["run"] = 2 });
        return graph;
    }

    // The newest fulfilment run after the given one, waited for until it is there.
    private async Task<long> NextRun(long after)
    {
        var run = await Until(
                async () =>
                {
                    var items = (await _operations.Executions(Train).ConfigureAwait(false))
                        .GetProperty("items")
                        .EnumerateArray()
                        .Where(i => i.GetProperty("id").GetInt64() > after)
                        .ToList();
                    return items.Count == 0
                        ? (JsonElement?)null
                        : items.MaxBy(i => i.GetProperty("id").GetInt64());
                },
                TimeSpan.FromSeconds(60),
                "a fulfilment run"
            )
            .ConfigureAwait(false);
        return run.GetProperty("id").GetInt64();
    }

    private async Task<JsonElement?> Run(long id) =>
        (await _operations.Executions(Train).ConfigureAwait(false))
            .GetProperty("items")
            .EnumerateArray()
            .Cast<JsonElement?>()
            .FirstOrDefault(i => i?.GetProperty("id").GetInt64() == id);

    private static JsonElement? Settled(JsonElement? run, string state) =>
        run is { } r
        && string.Equals(r.GetProperty("trainState").GetString(), state, StringComparison.Ordinal)
            ? r
            : null;

    private static JsonElement? Packing(JsonElement graph) =>
        Nodes(graph)
            .Any(n =>
                string.Equals(Junction(n), "PackOrderJunction", StringComparison.Ordinal)
                && n.GetProperty("steps").GetArrayLength() > 0
            )
            ? graph
            : null;

    // Each step of one run as the hub recorded it, as two events: one at its start and one after
    // its duration. A step the crash cut short ends at the crash, interrupted.
    private void Steps(int run, JsonElement graph, long? crashed)
    {
        foreach (var node in Nodes(graph))
        {
            var name = Junction(node);
            if (name is null)
                continue;
            var steps = node.GetProperty("steps").EnumerateArray().ToList();
            var state = node.GetProperty("state").GetString();
            var fields = new JsonObject
            {
                ["run"] = run,
                ["step"] = name,
                ["node"] = node.GetProperty("id").GetString(),
                ["state"] = state,
                ["checkpointed"] = node.GetProperty("checkpointed").GetBoolean(),
            };
            if (steps.Count == 0)
            {
                // A step with nothing recorded: the checkpoint, which stores and runs nothing,
                // or, on a resumed run, a step before it, restored rather than run.
                _timeline.Add("nosteps", fields);
                continue;
            }
            var step = steps[^1];
            var started = At(step, "startedAt");
            long? ended =
                step.TryGetProperty("durationMs", out var d) && d.ValueKind == JsonValueKind.Number
                    ? started + (long)Math.Round(d.GetDouble(), MidpointRounding.AwayFromZero)
                    : crashed;
            var start = (JsonObject)fields.DeepClone();
            start["status"] = "running";
            _timeline.Add(started, "step", start);
            if (ended is { } end)
            {
                fields["status"] = string.Equals(state, "COMPLETED", StringComparison.Ordinal)
                    ? "completed"
                    : "interrupted";
                _timeline.Add(end, "step", fields);
            }
        }
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement graph) =>
        graph.GetProperty("allNodes").EnumerateArray();

    // The junction a node runs, or "Checkpoint" for the checkpoint; null for the rest.
    private static string? Junction(JsonElement node)
    {
        var kind = node.GetProperty("kind").GetString();
        if (string.Equals(kind, "CHECKPOINT", StringComparison.Ordinal))
            return "Checkpoint";
        return
            string.Equals(kind, "CHAIN", StringComparison.Ordinal)
            && node.TryGetProperty("junction", out var j)
            && j.ValueKind == JsonValueKind.String
            ? j.GetString()
            : null;
    }

    private static bool Checkpointed(JsonElement graph) =>
        Nodes(graph).Any(n => n.GetProperty("checkpointed").GetBoolean());

    private static int LabelsBought(JsonElement graph) =>
        Nodes(graph)
            .Where(n => string.Equals(Junction(n), "BuyLabelJunction", StringComparison.Ordinal))
            .SelectMany(n => n.GetProperty("steps").EnumerateArray())
            .Count(s =>
                string.Equals(
                    s.GetProperty("state").GetString(),
                    "COMPLETED",
                    StringComparison.Ordinal
                )
            );

    private long At(JsonElement item, string field) =>
        _timeline.At(item.GetProperty(field).GetDateTimeOffset());

    private static async Task<JsonElement> Until(
        Func<Task<JsonElement?>> found,
        TimeSpan timeout,
        string what
    )
    {
        for (var waited = TimeSpan.Zero; waited < timeout; waited += TimeSpan.FromMilliseconds(200))
        {
            if (await found().ConfigureAwait(false) is { } value)
                return value;
            await Task.Delay(TimeSpan.FromMilliseconds(200), Clock).ConfigureAwait(false);
        }
        throw new TimeoutException($"Timed out waiting for {what}.");
    }
}
