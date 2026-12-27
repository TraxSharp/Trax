using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Npgsql;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// One release of the shop while people use it, recorded in the runner, where there is no cluster
// for trax deploy to deploy to. The shop's hub and worker run as processes on the suite's Postgres
// and RabbitMQ, and the recorder takes the steps trax deploy takes on Kubernetes
// (Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesDeployer.cs), in its order:
//
// 1. the new version's hub with --trax-migrate, as the migrate Job runs it;
// 2. the same with --trax-drain and the environment's drain timeout, as the drain Job runs it: no
//    host starts new work, and it exits once nothing is busy;
// 3. the new hub and worker started beside the old ones; requests go to a hub only once it answers
//    its health check, and the old one is taken out, given the preStop's ten seconds and sent
//    SIGTERM, as a rolling update with maxSurge 1 does; the old worker is sent SIGTERM once the new
//    one is up;
// 4. the same hub with --trax-resume, as the resume Job runs it, once both services have rolled.
//
// Customers place an order every few seconds the whole time, each on the hub the "Service" gives
// her, and someone browses the catalogue every 0.2 seconds. The orders are real: the worker packs
// each one (FakeWarehouse: two seconds to choose a box, ten to pack). Nothing is marked running or
// ended by hand: every run's state is read from trax.metadata as the shop wrote it, and the
// process that ran it from its host_instance_id. Both versions are the same build.
internal sealed partial class ReleaseTake : IAsyncDisposable
{
    private static readonly TimeProvider Clock = TimeProvider.System;

    // The shop's cluster environment in trax.deploy.json.
    public const string DrainTimeout = "00:05:00";

    // KubernetesTarget.PreStopSeconds: how long a hub's pod sleeps once it is taken out of the
    // Service before it is sent SIGTERM.
    public const int PreStopSeconds = 10;

    private static readonly TimeSpan OrderEvery = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ProbeEvery = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan StartWithin = TimeSpan.FromSeconds(120);

    private static readonly Dictionary<string, string> Quiet = new(StringComparer.Ordinal)
    {
        ["Logging__LogLevel__Default"] = "Warning",
    };

    private static readonly Dictionary<string, string> NoMigration = new(StringComparer.Ordinal)
    {
        // What trax deploy sets on every process but the migrate Job's.
        ["TRAX_MIGRATIONS"] = "skip",
    };

    private readonly PersistedDocuments _documents;
    private readonly string _catalogue;
    private readonly Lock _lock = new();
    private readonly List<JsonObject> _cli = [];
    private readonly Dictionary<string, JsonObject> _processes = new(StringComparer.Ordinal);
    private readonly List<JsonArray> _probes = [];
    private readonly Dictionary<long, JsonObject> _runs = [];
    private readonly Dictionary<int, string> _hosts = [];
    private readonly List<ShopProcess> _ready = [];
    private readonly List<ShopProcess> _all = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _stopOrders = new();
    private Timeline _timeline = new(Clock);
    private bool _started;
    private int _turn;
    private int _orders;
    private int _placed;

    private ReleaseTake(PersistedDocuments documents, string catalogue)
    {
        _documents = documents;
        _catalogue = catalogue;
    }

    public static async Task<JsonObject> Record(PersistedDocuments documents)
    {
        var take = new ReleaseTake(documents, await CatalogueId().ConfigureAwait(false));
        await using (take.ConfigureAwait(false))
            return await take.Run().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _stopOrders.CancelAsync().ConfigureAwait(false);
        foreach (var process in _all)
            await process.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
        _stopOrders.Dispose();
    }

    private async Task<JsonObject> Run()
    {
        try
        {
            return await Release().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            // What was recorded up to the failure, to say why.
            throw new InvalidOperationException(
                $"{ex.Message} Recorded so far: {Written(_timeline.Now).ToJsonString()}",
                ex
            );
        }
    }

    private async Task<JsonObject> Release()
    {
        var (hubV1, workerV1) = await StartV1().ConfigureAwait(false);
        var probes = Probe(_stop.Token);
        var watch = Watch(_stop.Token);
        var customers = Customers(_stopOrders.Token);

        // The release starts once the worker is packing.
        await Until(
                () => RunsWhere(r => r["started"] is not null).Count > 0,
                TimeSpan.FromSeconds(90),
                "the first order to be packed"
            )
            .ConfigureAwait(false);

        await Step(
                "migrate",
                ["--trax-migrate"],
                new Dictionary<string, string>(StringComparer.Ordinal)
            )
            .ConfigureAwait(false);
        await Step("drain", ["--trax-drain", DrainTimeout], NoMigration).ConfigureAwait(false);
        var hubRoll = await Roll(hubV1, workerV1).ConfigureAwait(false);
        await Step("resume", ["--trax-resume"], NoMigration).ConfigureAwait(false);
        await hubRoll.ConfigureAwait(false);
        await _stopOrders.CancelAsync().ConfigureAwait(false);
        await customers.ConfigureAwait(false);

        // The new version takes the work that waited: the recording ends once it has packed an
        // order.
        await Until(
                () =>
                    RunsWhere(r =>
                        string.Equals(
                            r["by"]?.GetValue<string>(),
                            "worker v2",
                            StringComparison.Ordinal
                        ) && r["ended"] is not null
                    ).Count > 0,
                TimeSpan.FromSeconds(120),
                "the new worker to pack an order"
            )
            .ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(1), Clock, CancellationToken.None)
            .ConfigureAwait(false);
        var duration = _timeline.Now;
        await _stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(probes, watch).ConfigureAwait(false);
        return Written(duration);
    }

    // v1, as the last deploy left it: the hub first, which migrates in Development, then the
    // worker. The recording starts with both serving.
    private async Task<(ShopProcess Hub, ShopProcess Worker)> StartV1()
    {
        await Shop.Reset().ConfigureAwait(false);
        var hub = Server("Shopfront.Hub", "hub v1", "http://127.0.0.1:5281", Quiet);
        await hub.WaitUntilLive(Clock, StartWithin).ConfigureAwait(false);
        var worker = Server("Shopfront.Worker", "worker v1", "http://127.0.0.1:5282", Quiet);
        await worker.WaitUntilLive(Clock, StartWithin).ConfigureAwait(false);
        _timeline = new Timeline(Clock);
        _started = true;
        Event("hub v1", "hub", "v1", "ready");
        Event("worker v1", "worker", "v1", "ready");
        lock (_lock)
            _ready.Add(hub);
        return (hub, worker);
    }

    // The roll: both services at once, each on its own, as the cluster rolls each Deployment.
    // Returns once both have rolled, as the deploy sees it, with the old hub still on its way out.
    private async Task<Task> Roll(ShopProcess hubV1, ShopProcess workerV1)
    {
        Say("$ dotnet Shopfront.Hub.dll        # v2, beside v1");
        var hubV2 = Server("Shopfront.Hub", "hub v2", "http://127.0.0.1:5283", Quiet, NoMigration);
        Say("$ dotnet Shopfront.Worker.dll     # v2, beside v1");
        var workerV2 = Server(
            "Shopfront.Worker",
            "worker v2",
            "http://127.0.0.1:5284",
            Quiet,
            NoMigration
        );
        var hubRolled = new TaskCompletionSource();
        var hubRoll = RollHub(hubV1, hubV2, hubRolled);
        var workerRoll = RollWorker(workerV1, workerV2);
        await Task.WhenAny(hubRolled.Task, hubRoll).ConfigureAwait(false);
        if (hubRoll.IsFaulted)
            await hubRoll.ConfigureAwait(false);
        await Task.WhenAll(hubRolled.Task, workerRoll).ConfigureAwait(false);
        return hubRoll;
    }

    // The hub's Deployment: v2 gets requests once it is live, then v1 is taken out, sleeps the
    // preStop and is sent SIGTERM. The rollout is done, for the deploy, once v1 is on its way out.
    private async Task RollHub(ShopProcess v1, ShopProcess v2, TaskCompletionSource rolled)
    {
        await v2.WaitUntilLive(Clock, StartWithin).ConfigureAwait(false);
        Event("hub v2", "hub", "v2", "ready");
        lock (_lock)
        {
            _ready.Add(v2);
            _ready.Remove(v1);
        }
        Event("hub v1", "hub", "v1", "stopping");
        rolled.SetResult();
        await Task.Delay(TimeSpan.FromSeconds(PreStopSeconds), Clock, CancellationToken.None)
            .ConfigureAwait(false);
        Say("$ kill -TERM <hub v1>");
        await v1.Stop().ConfigureAwait(false);
        await v1.Exited(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        Event("hub v1", "hub", "v1", "gone");
    }

    // The worker's Deployment: v1 is sent SIGTERM once v2 is up.
    private async Task RollWorker(ShopProcess v1, ShopProcess v2)
    {
        await v2.WaitUntilLive(Clock, StartWithin).ConfigureAwait(false);
        Event("worker v2", "worker", "v2", "ready");
        Event("worker v1", "worker", "v1", "stopping");
        Say("$ kill -TERM <worker v1>");
        await v1.Stop().ConfigureAwait(false);
        await v1.Exited(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        Event("worker v1", "worker", "v1", "gone");
    }

    // A step of the release: the new version's hub run once with `args`, its own report kept
    // line by line. It must exit 0.
    private async Task Step(
        string name,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string> environment
    )
    {
        Say($"$ dotnet Shopfront.Hub.dll {string.Join(' ', args)}");
        Event(name, name, "v2", "starting", "job");
        var process = ShopProcess.Start(
            "Shopfront.Hub",
            args,
            url: null,
            environment,
            line => Reported(name, line)
        );
        lock (_lock)
            _all.Add(process);
        var code = await process.Exited(TimeSpan.FromMinutes(7)).ConfigureAwait(false);
        Event(name, name, "v2", code == 0 ? "done" : "failed", "job");
        if (code != 0)
            throw new InvalidOperationException(
                $"{name} exited {code.ToString(CultureInfo.InvariantCulture)}: {process.Output}"
            );
    }

    // What a step says about its work, from Trax's own log, as a deploy's log shows it.
    private void Reported(string step, string line)
    {
        var match = OwnLine.Match(line);
        if (!match.Success)
            return;
        lock (_lock)
            _cli.Add(
                new JsonObject
                {
                    ["t"] = _timeline.Now,
                    ["from"] = step,
                    ["text"] = match.Groups["text"].Value.Trim(),
                }
            );
    }

    private void Say(string text)
    {
        lock (_lock)
            _cli.Add(
                new JsonObject
                {
                    ["t"] = _timeline.Now,
                    ["from"] = "recorder",
                    ["text"] = text,
                }
            );
    }

    private ShopProcess Server(
        string program,
        string name,
        string url,
        params IReadOnlyDictionary<string, string>[] environment
    )
    {
        var merged = environment
            .SelectMany(e => e)
            .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        var process = ShopProcess.Start(program, [], url, merged);
        lock (_lock)
        {
            _all.Add(process);
            _hosts[process.Id] = name;
        }
        if (_started)
            Event(name, name.Split(' ')[0], name.Split(' ')[1], "starting");
        return process;
    }

    private void Event(string name, string service, string tag, string state, string kind = "app")
    {
        lock (_lock)
        {
            if (!_processes.TryGetValue(name, out var process))
                _processes[name] = process = new JsonObject
                {
                    ["name"] = name,
                    ["service"] = service,
                    ["kind"] = kind,
                    ["tag"] = tag,
                    ["events"] = new JsonArray(),
                };
            process["events"]
                .NotNull()
                .AsArray()
                .Add(new JsonObject { ["t"] = _timeline.Now, ["state"] = state });
        }
    }

    // The hub the Service would send this request to: the ready ones, in turn.
    private ShopProcess? Routed()
    {
        lock (_lock)
            return _ready.Count == 0 ? null : _ready[_turn++ % _ready.Count];
    }

    // Someone browsing the catalogue, as the storefront asks for it, every 0.2 seconds.
    private async Task Probe(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        while (!ct.IsCancellationRequested)
        {
            var at = _timeline.Now;
            var ok = await Browse(http, Routed(), ct).ConfigureAwait(false);
            lock (_lock)
                _probes.Add(new JsonArray(at, ok ? 1 : 0));
            try
            {
                await Task.Delay(ProbeEvery, Clock, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task<bool> Browse(HttpClient http, ShopProcess? hub, CancellationToken ct)
    {
        if (hub?.Url is null)
            return false;
        try
        {
            using var response = await http.PostAsJsonAsync(
                    new Uri($"{hub.Url}/trax/graphql"),
                    new { id = _catalogue, variables = new { } },
                    ct
                )
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return false;
            var answer = await response
                .Content.ReadFromJsonAsync<JsonElement>(ct)
                .ConfigureAwait(false);
            return !answer.TryGetProperty("errors", out _)
                && answer
                    .GetProperty("data")
                    .GetProperty("discover")
                    .GetProperty("products")
                    .GetProperty("nodes")
                    .ValueKind == JsonValueKind.Array;
        }
        catch (Exception ex)
            when (ex
                    is HttpRequestException
                        or TaskCanceledException
                        or JsonException
                        or KeyNotFoundException
                        or InvalidOperationException
            )
        {
            return false;
        }
    }

    // A customer every few seconds, each checking out a mug or a T-shirt on the hub she reached.
    private async Task Customers(CancellationToken ct)
    {
        var orders = new List<Task>();
        while (!ct.IsCancellationRequested)
        {
            var hub = Routed();
            if (hub is not null)
                orders.Add(Order(hub, Interlocked.Increment(ref _orders)));
            try
            {
                await Task.Delay(OrderEvery, Clock, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        await Task.WhenAll(orders).ConfigureAwait(false);
    }

    // One checkout, start to Place order, on one hub: a Development token is signed with a key
    // that hub made up when it started, where a deployment's identity provider signs for all of
    // them, so a customer stays on the hub that signed her in.
    private async Task Order(ShopProcess hub, int n)
    {
        var who = string.Create(CultureInfo.InvariantCulture, $"customer-{n}");
        var sku = n % 2 == 0 ? "TEE" : "MUG";
        using var screen = await Storefront
            .SignIn(new HttpClient { BaseAddress = new Uri(hub.Url.NotNull()) }, who)
            .ConfigureAwait(false);
        var id = (await Checkout(screen, who, "start").ConfigureAwait(false))
            .GetProperty("id")
            .GetString()
            .NotNull();
        await Checkout(
                screen,
                who,
                "setLines",
                ("id", id),
                ("input", new { lines = new[] { new { sku, quantity = 1 } } })
            )
            .ConfigureAwait(false);
        await Checkout(
                screen,
                who,
                "setAddress",
                ("id", id),
                ("input", new { address = "1 Main St" })
            )
            .ConfigureAwait(false);
        await Checkout(
                screen,
                who,
                "choosePayment",
                ("id", id),
                ("input", new { paymentToken = CheckoutScenarios.Card })
            )
            .ConfigureAwait(false);
        await Checkout(screen, who, "placeOrder", ("id", id)).ConfigureAwait(false);
        Interlocked.Increment(ref _placed);
    }

    private async Task<JsonElement> Checkout(
        Storefront screen,
        string who,
        string operation,
        params (string Name, object? Value)[] values
    )
    {
        var variables = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);
        variables["requestId"] = $"{who}-{operation}";
        var response = await screen
            .Send(_documents.Checkout(operation), variables)
            .ConfigureAwait(false);
        if (response.TryGetProperty("errors", out var errors))
            throw new InvalidOperationException($"{who} {operation}: {errors.GetRawText()}");
        var answer = response
            .GetProperty("data")
            .GetProperty("machines")
            .GetProperty("checkout")
            .GetProperty(operation);
        if (
            answer.TryGetProperty("problem", out var problem)
            && problem.ValueKind == JsonValueKind.Object
        )
            throw new InvalidOperationException($"{who} {operation}: {problem.GetRawText()}");
        return answer;
    }

    // Every fulfilment as trax.metadata has it, read every 0.1 seconds: when it was first seen in
    // progress and first seen finished, and which process ran it.
    private async Task Watch(CancellationToken ct)
    {
        var connection = new NpgsqlConnection(Shop.ConnectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await ReadRuns(connection, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), Clock, ct)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task ReadRuns(NpgsqlConnection connection, CancellationToken ct)
    {
        var command = new NpgsqlCommand(
            "SELECT id, name, train_state::text, host_instance_id FROM trax.metadata "
                + "WHERE name LIKE '%FulfilOrder%' ORDER BY id",
            connection
        );
        await using (command.ConfigureAwait(false))
        {
            var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var id = reader.GetInt64(0);
                    var name = reader.GetString(1);
                    var state = reader.GetString(2);
                    var host = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                        ? null
                        : reader.GetString(3);
                    Seen(id, name, state, host);
                }
            }
        }
    }

    private void Seen(long id, string name, string state, string? host)
    {
        var at = _timeline.Now;
        lock (_lock)
        {
            if (!_runs.TryGetValue(id, out var run))
                _runs[id] = run = new JsonObject
                {
                    ["id"] = id,
                    ["name"] = name,
                    ["started"] = null,
                    ["ended"] = null,
                    ["state"] = state,
                    ["by"] = null,
                };
            run["state"] = state;
            // A queued run carries the host that queued it until a worker takes it, and the one
            // that ran it from then on.
            if (host is not null && run["ended"] is null)
                run["by"] = _hosts
                    .Where(h =>
                        host.EndsWith(
                            string.Create(CultureInfo.InvariantCulture, $"-{h.Key}"),
                            StringComparison.Ordinal
                        )
                    )
                    .Select(h => h.Value)
                    .FirstOrDefault(host);
            var finished = state is "completed" or "failed" or "cancelled";
            if (
                run["started"] is null
                && (string.Equals(state, "in_progress", StringComparison.Ordinal) || finished)
            )
                run["started"] = at;
            if (run["ended"] is null && finished)
                run["ended"] = at;
        }
    }

    private List<JsonObject> RunsWhere(Func<JsonObject, bool> test)
    {
        lock (_lock)
            return [.. _runs.Values.Where(test).Select(r => (JsonObject)r.DeepClone())];
    }

    private static async Task Until(Func<bool> done, TimeSpan within, string what)
    {
        var deadline = Clock.GetUtcNow() + within;
        while (!done())
        {
            if (Clock.GetUtcNow() > deadline)
                throw new TimeoutException($"Waited {within} for {what}.");
            await Task.Delay(TimeSpan.FromMilliseconds(100), Clock).ConfigureAwait(false);
        }
    }

    private JsonObject Written(long duration)
    {
        lock (_lock)
        {
            var cli = new JsonArray([
                .. _cli.OrderBy(l => l["t"]?.GetValue<long>() ?? 0).Select(l => l.DeepClone()),
            ]);
            var runs = new JsonArray([
                .. _runs.Values.Where(r => r["started"] is not null).Select(r => r.DeepClone()),
            ]);
            return new JsonObject
            {
                ["duration"] = duration,
                ["probe"] = "hub",
                ["drainTimeout"] = DrainTimeout,
                ["preStopSeconds"] = PreStopSeconds,
                ["orders"] = _placed,
                ["cli"] = cli,
                ["processes"] = new JsonArray([.. _processes.Values.Select(p => p.DeepClone())]),
                ["probes"] = new JsonArray([.. _probes.Select(p => p.DeepClone())]),
                ["runs"] = runs,
            };
        }
    }

    // The storefront's catalogue query, by the persisted id the hub registers it under.
    private static async Task<string> CatalogueId()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "shop", "catalogue.g.ts.txt");
        var text = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        var match = CatalogueIdLine.Match(text);
        return match.Success
            ? match.Groups["id"].Value
            : throw new InvalidOperationException($"{path} names no catalogue document.");
    }

    [GeneratedRegex(
        "^(?:info|warn|fail): Trax\\.Effect\\.Data\\.[A-Za-z.]+\\[\\d+\\] (?<text>.+)$",
        RegexOptions.ExplicitCapture,
        1000
    )]
    private static partial Regex OwnLine { get; }

    [GeneratedRegex("catalogueDocumentId = \"(?<id>[^\"]+)\"", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex CatalogueIdLine { get; }
}
