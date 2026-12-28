using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// One recording of one checkout. The customer's laptop sends every request, as the storefront's
// generated client sends it; the laptop and her phone, two sockets signed in as her, each follow
// the checkout by its push; and once the order is placed, the laptop follows the workflow the
// checkout runs. Everything goes on the timeline with the time it arrived.
internal sealed class CheckoutTake : IAsyncDisposable
{
    // The recorder's own clock: the real one, which the timeline and the pauses between requests read.
    private static readonly TimeProvider Clock = TimeProvider.System;

    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(900);

    // The steps PlaceOrderTrain runs after its fraud check lets an order through, in its order.
    private static readonly string[] AfterTheCheck =
    [
        "ReserveStockJunction",
        "TakePaymentJunction",
        "ConfirmOrderJunction",
        "QueueFulfilmentJunction",
    ];

    // The one step PlaceOrderTrain runs after its fraud check holds an order.
    private static readonly string[] AfterAHold = ["RefuseOrderJunction"];

    // How far apart the two presses of a double click are.
    private static readonly TimeSpan DoubleClick = TimeSpan.FromMilliseconds(120);

    private readonly Shop _shop;
    private readonly PersistedDocuments _documents;
    private readonly CheckoutScenario _scenario;
    private readonly Storefront _laptop;
    private readonly Storefront _phone;
    private readonly PushSocket _laptopSocket;
    private readonly PushSocket _phoneSocket;
    private readonly Screen _laptopScreen = new("laptop");
    private readonly Screen _phoneScreen = new("phone");
    private readonly Dictionary<string, long?> _answered = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private int _requests;
    private Storefront? _outsider;
    private PushSocket? _outsiderSocket;

    private CheckoutTake(
        Shop shop,
        PersistedDocuments documents,
        CheckoutScenario scenario,
        (Storefront Laptop, Storefront Phone) screens,
        (PushSocket Laptop, PushSocket Phone) sockets
    )
    {
        _shop = shop;
        _documents = documents;
        _scenario = scenario;
        (_laptop, _phone) = screens;
        (_laptopSocket, _phoneSocket) = sockets;
        Timeline = new Timeline(Clock);
    }

    public Timeline Timeline { get; }

    public string User => $"shopper-{_scenario.Key}";

    public static async Task<JsonObject> Record(
        Shop shop,
        PersistedDocuments documents,
        CheckoutScenario scenario,
        IReadOnlyDictionary<string, (string Name, decimal Price)> catalogue
    )
    {
        var user = $"shopper-{scenario.Key}";
        var laptop = await Storefront.SignIn(shop.Hub, user).ConfigureAwait(false);
        var phone = await Storefront.SignIn(shop.Hub, user).ConfigureAwait(false);
        var laptopSocket = await PushSocket.Open(shop.Hub, laptop.Token).ConfigureAwait(false);
        var phoneSocket = await PushSocket.Open(shop.Hub, phone.Token).ConfigureAwait(false);
        var take = new CheckoutTake(
            shop,
            documents,
            scenario,
            (laptop, phone),
            (laptopSocket, phoneSocket)
        );
        await using (take.ConfigureAwait(false))
        {
            if (scenario.Outsider)
            {
                take._outsider = await Storefront
                    .SignIn(shop.Hub, $"grace-{scenario.Key}")
                    .ConfigureAwait(false);
                take._outsiderSocket = await PushSocket
                    .Open(shop.Hub, take._outsider.Token)
                    .ConfigureAwait(false);
            }
            var (instanceId, runId) = await take.Run(catalogue).ConfigureAwait(false);
            return await take.Written(catalogue, instanceId, runId).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _laptopSocket.DisposeAsync().ConfigureAwait(false);
        await _phoneSocket.DisposeAsync().ConfigureAwait(false);
        if (_outsiderSocket is not null)
            await _outsiderSocket.DisposeAsync().ConfigureAwait(false);
        _outsider?.Dispose();
        _laptop.Dispose();
        _phone.Dispose();
    }

    private async Task<(string InstanceId, string RunId)> Run(
        IReadOnlyDictionary<string, (string Name, decimal Price)> catalogue
    )
    {
        var started = await Send("start", "Open the checkout", Variables()).ConfigureAwait(false);
        var id = started.GetProperty("id").GetString().NotNull();
        await Follow(id).ConfigureAwait(false);
        await TryAsAnOutsider(id).ConfigureAwait(false);

        await Task.Delay(Pace, Clock).ConfigureAwait(false);
        var lines = _scenario.Cart.Select(p => new { sku = p.Sku, quantity = p.Quantity }).ToList();
        var filled = await Send(
                "setLines",
                $"Put {CartText(catalogue)} in the cart",
                Variables(("id", id), ("input", new { lines }))
            )
            .ConfigureAwait(false);
        var revision = filled.GetProperty("revision").GetInt64();
        await WaitFor(
                () => _phoneScreen.Revision >= revision,
                TimeSpan.FromSeconds(10),
                "the phone to see the cart"
            )
            .ConfigureAwait(false);

        await Task.Delay(Pace, Clock).ConfigureAwait(false);
        await Send(
                "setAddress",
                "Send it to 1 Main St",
                Variables(("id", id), ("input", new { address = "1 Main St" }))
            )
            .ConfigureAwait(false);
        await Task.Delay(Pace, Clock).ConfigureAwait(false);
        await Send(
                "choosePayment",
                "Pay by card",
                Variables(("id", id), ("input", new { paymentToken = _scenario.PaymentToken }))
            )
            .ConfigureAwait(false);
        await Task.Delay(Pace, Clock).ConfigureAwait(false);
        var runId = await PlaceOrder(id).ConfigureAwait(false);
        return (id, runId);
    }

    // Place order, pressed once or twice in a hurry: one request, sent again under the same id.
    private async Task<string> PlaceOrder(string id)
    {
        var press = RequestId("place");
        var presses = Enumerable
            .Range(0, _scenario.Presses)
            .Select(async i =>
            {
                await Task.Delay(DoubleClick * i, Clock).ConfigureAwait(false);
                return await Send(
                        "placeOrder",
                        i == 0 ? "Place order" : "Place order (pressed again)",
                        Variables(("id", id), ("requestId", press))
                    )
                    .ConfigureAwait(false);
            })
            .ToList();
        var answers = await Task.WhenAll(presses).ConfigureAwait(false);
        if (answers.Select(a => a.GetProperty("revision").GetInt64()).Distinct().Skip(1).Any())
            throw new InvalidOperationException(
                $"{_scenario.Key}: the presses were answered differently: {string.Join(" | ", answers.Select(a => a.GetRawText()))}"
            );

        var runId = await RunOf(id, answers[0]).ConfigureAwait(false);
        var progress = await _laptopSocket
            .Subscribe(_documents.RunProgressEvents, new { runId }, RunProgressPushed)
            .ConfigureAwait(false);
        try
        {
            await WaitFor(
                    () => _laptopScreen.Shows(_scenario.End) && _phoneScreen.Shows(_scenario.End),
                    TimeSpan.FromSeconds(150),
                    $"both screens to show {_scenario.End}"
                )
                .ConfigureAwait(false);
        }
        catch (TimeoutException timedOut)
        {
            // What the hub holds, to say why.
            var checkout = await _laptop
                .Send(_documents.Checkout("get"), new { id })
                .ConfigureAwait(false);
            var run = await _laptop
                .Send(_documents.RunProgress, new { runId })
                .ConfigureAwait(false);
            throw new TimeoutException(
                $"{_scenario.Key}: {timedOut.Message} The laptop shows {_laptopScreen.State}, the phone {_phoneScreen.State}. The checkout: {checkout.GetRawText()} The run: {run.GetRawText()}",
                timedOut
            );
        }
        await _laptopSocket.Complete(progress).ConfigureAwait(false);
        await ReadRun(runId).ConfigureAwait(false);
        return runId;
    }

    // The run the checkout's Placing state started: on the answer to Place order, or read again
    // until it is there.
    private async Task<string> RunOf(string id, JsonElement answer)
    {
        for (var tries = 0; tries < 50; tries++)
        {
            if (
                answer.TryGetProperty("invokedRun", out var run)
                && run.ValueKind == JsonValueKind.Object
                && run.GetProperty("runId").GetString() is { } runId
            )
                return runId;
            await Task.Delay(TimeSpan.FromMilliseconds(100), Clock).ConfigureAwait(false);
            var read = await _laptop
                .Send(_documents.Checkout("get"), new { id })
                .ConfigureAwait(false);
            answer = read.GetProperty("data")
                .GetProperty("machines")
                .GetProperty("checkout")
                .GetProperty("get");
        }
        throw new InvalidOperationException($"{_scenario.Key}: the checkout started no run.");
    }

    private async Task Follow(string id)
    {
        foreach (
            var (socket, screen) in new[]
            {
                (_laptopSocket, _laptopScreen),
                (_phoneSocket, _phoneScreen),
            }
        )
            await socket
                .Subscribe(
                    _documents.Checkout("changed"),
                    new { id },
                    payload => Pushed(screen, payload)
                )
                .ConfigureAwait(false);
        // The push opens with the checkout as it is; a hub that sends nothing until it changes
        // is followed all the same.
        await WaitFor(
                () => _laptopScreen.Revision >= 1 && _phoneScreen.Revision >= 1,
                TimeSpan.FromSeconds(3),
                what: null
            )
            .ConfigureAwait(false);
    }

    // Grace, another customer, signed in as Grace, asks to follow this checkout and to read it, by its
    // id. Whatever the hub sends Grace goes on the timeline as it came.
    private async Task TryAsAnOutsider(string id)
    {
        if (_outsider is null || _outsiderSocket is null)
            return;
        Timeline.Add(
            "request",
            new JsonObject
            {
                ["screen"] = "outsider",
                ["operation"] = "changed",
                ["label"] = "Follow the checkout",
            }
        );
        await _outsiderSocket
            .Subscribe(
                _documents.Checkout("changed"),
                new { id },
                payload =>
                    Timeline.Add(
                        "outsider",
                        new JsonObject
                        {
                            ["operation"] = "changed",
                            ["payload"] = JsonNode.Parse(payload.GetRawText()),
                        }
                    )
            )
            .ConfigureAwait(false);
        Timeline.Add(
            "request",
            new JsonObject
            {
                ["screen"] = "outsider",
                ["operation"] = "get",
                ["label"] = "Read the checkout",
            }
        );
        var read = await _outsider
            .Send(_documents.Checkout("get"), new { id })
            .ConfigureAwait(false);
        Timeline.Add(
            "outsider",
            new JsonObject
            {
                ["operation"] = "get",
                ["payload"] = JsonNode.Parse(read.GetRawText()),
            }
        );
    }

    private void Pushed(Screen screen, JsonElement payload)
    {
        var at = Timeline.Now;
        if (payload.TryGetProperty("errors", out var errors))
        {
            Timeline.Add(
                at,
                "problem",
                new JsonObject
                {
                    ["screen"] = screen.Name,
                    ["errors"] = JsonNode.Parse(errors.GetRawText()),
                }
            );
            return;
        }
        if (
            !payload.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || data.GetProperty("checkoutChanged") is not { ValueKind: JsonValueKind.Object } change
            || change.TryGetProperty("gone", out var gone) && gone.ValueKind == JsonValueKind.True
            || change.TryGetProperty("problem", out var problem)
                && problem.ValueKind == JsonValueKind.Object
            || change.GetProperty("revision").ValueKind != JsonValueKind.Number
        )
            return;
        var revision = change.GetProperty("revision").GetInt64();
        var state = change.GetProperty("state").GetString();
        if (screen.Take(revision, state))
            Timeline.Add(
                at,
                "push",
                new JsonObject
                {
                    ["screen"] = screen.Name,
                    ["revision"] = revision,
                    ["state"] = state,
                }
            );
    }

    // A step of the workflow, as the laptop's progress stream delivered it.
    private void RunProgressPushed(JsonElement payload)
    {
        var at = Timeline.Now;
        if (
            !payload.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || data.GetProperty("runProgress") is not { ValueKind: JsonValueKind.Object } progress
        )
        {
            Timeline.Add(
                at,
                "problem",
                new JsonObject
                {
                    ["screen"] = "laptop",
                    ["errors"] = JsonNode.Parse(payload.GetRawText()),
                }
            );
            return;
        }
        var step =
            progress.TryGetProperty("step", out var s) && s.ValueKind == JsonValueKind.Object
                ? s
                : (JsonElement?)null;
        Timeline.Add(
            at,
            "progress",
            new JsonObject
            {
                ["screen"] = "laptop",
                ["sequence"] = progress.GetProperty("sequence").GetInt64(),
                ["state"] = progress.GetProperty("state").GetString(),
                ["step"] = step?.GetProperty("name").GetString(),
                ["stepState"] = step?.GetProperty("state").GetString(),
            }
        );
    }

    // The run's steps as the hub recorded them, each timed by its own start and end. The shop
    // withholds the names of the steps after the fraud check from the customer, since which of
    // them ran would tell her the check's answer: the recorder names them by position, in the
    // order PlaceOrderTrain chains them when the check lets the order through, and marks them.
    private async Task ReadRun(string runId)
    {
        var read = await _laptop.Send(_documents.RunProgress, new { runId }).ConfigureAwait(false);
        var run = read.GetProperty("data").GetProperty("runProgress");
        var failure = run.TryGetProperty("failure", out var f) ? f.GetString() : null;
        var held =
            failure?.StartsWith(
                "We could not take this order without a check",
                StringComparison.Ordinal
            )
            is true;
        if (held != _scenario.Held)
            throw new InvalidOperationException(
                held
                    ? $"{_scenario.Key}: the fraud check held the order."
                    : $"{_scenario.Key}: the fraud check let the order through."
            );
        var after = held ? AfterAHold : AfterTheCheck;
        var withheld = 0;
        foreach (var step in run.GetProperty("steps").EnumerateArray())
        {
            var hidden =
                step.TryGetProperty("nameWithheld", out var w) && w.ValueKind == JsonValueKind.True;
            var name = hidden ? after[withheld++] : step.GetProperty("name").GetString() ?? "";
            StepEvents(step, name, hidden, failure);
        }
        Timeline.Add(
            "run",
            new JsonObject
            {
                ["runId"] = runId,
                ["state"] = run.GetProperty("state").GetString(),
                ["failure"] = failure,
                ["retriedAs"] = run.TryGetProperty("retriedAs", out var r) ? r.GetString() : null,
            }
        );
    }

    private void StepEvents(JsonElement step, string name, bool named, string? failure)
    {
        var state = step.GetProperty("state").GetString();
        var started = step.GetProperty("startedAt").GetDateTimeOffset();
        var ended =
            step.TryGetProperty("endedAt", out var e) && e.ValueKind == JsonValueKind.String
                ? e.GetDateTimeOffset()
                : started;
        var attempt =
            step.TryGetProperty("attempt", out var a) && a.ValueKind == JsonValueKind.Number
                ? a.GetInt32()
                : 1;
        JsonObject Fields(string status) =>
            new()
            {
                ["attempt"] = attempt,
                ["step"] = name,
                ["stepKind"] = step.GetProperty("kind").GetString(),
                ["status"] = status,
            };
        JsonObject Marked(string status)
        {
            var fields = Fields(status);
            if (named)
                fields["named"] = "by position: the shop withholds it from the customer";
            return fields;
        }
        Timeline.Add(Timeline.At(started), "junction", Marked("running"));
        if (string.Equals(state, "IN_PROGRESS", StringComparison.Ordinal))
            return;
        var status = string.Equals(state, "COMPLETED", StringComparison.Ordinal)
            ? "completed"
            : "failed";
        var end = Marked(status);
        if (
            step.TryGetProperty("answer", out var answer)
            && answer.ValueKind == JsonValueKind.String
        )
            end["answer"] = answer.GetString();
        if (string.Equals(status, "failed", StringComparison.Ordinal))
            end["message"] = failure ?? $"{name} failed.";
        Timeline.Add(Timeline.At(ended), "junction", end);
    }

    // One typed operation from the laptop: its request, and the hub's whole answer.
    private async Task<JsonElement> Send(
        string operation,
        string label,
        Dictionary<string, object?> variables
    )
    {
        if (!variables.TryGetValue("requestId", out var given) || given is not string requestId)
            variables["requestId"] = requestId = RequestId(operation);
        Timeline.Add(
            "request",
            new JsonObject
            {
                ["operation"] = operation,
                ["requestId"] = requestId,
                ["label"] = label,
            }
        );
        var sent = Timeline.Now;
        var response = await _laptop
            .Send(_documents.Checkout(operation), variables)
            .ConfigureAwait(false);
        var at = Timeline.Now;
        if (response.TryGetProperty("errors", out var errors))
            throw new InvalidOperationException(
                $"{_scenario.Key} {operation}: {errors.GetRawText()}"
            );
        var answer = response
            .GetProperty("data")
            .GetProperty("machines")
            .GetProperty("checkout")
            .GetProperty(operation);
        Timeline.Add(at, "answer", Answered(operation, requestId, answer, at - sent));
        return answer;
    }

    private JsonObject Answered(string operation, string requestId, JsonElement answer, long ms)
    {
        var problem =
            answer.TryGetProperty("problem", out var p) && p.ValueKind == JsonValueKind.Object
                ? p
                : (JsonElement?)null;
        long? revision = problem is null ? answer.GetProperty("revision").GetInt64() : null;
        var fields = new JsonObject
        {
            ["operation"] = operation,
            ["requestId"] = requestId,
            ["ms"] = ms,
            ["revision"] = revision,
            ["state"] = problem is null ? answer.GetProperty("state").GetString() : null,
            ["problem"] = problem is { } refused ? JsonNode.Parse(refused.GetRawText()) : null,
        };
        lock (_lock)
        {
            if (_answered.TryGetValue(requestId, out var first))
                fields["replayed"] = problem is null && first == revision;
            else
                _answered[requestId] = revision;
        }
        return fields;
    }

    private static Dictionary<string, object?> Variables(
        params (string Name, object? Value)[] values
    ) => values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);

    private string RequestId(string what) =>
        $"{_scenario.Key}-{what}-{Interlocked.Increment(ref _requests).ToString(CultureInfo.InvariantCulture)}";

    private string CartText(IReadOnlyDictionary<string, (string Name, decimal Price)> catalogue) =>
        string.Join(
            " and ",
            _scenario.Cart.Select(p =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{p.Quantity} × {catalogue[p.Sku].Name}"
                )
            )
        );

    private static async Task WaitFor(Func<bool> condition, TimeSpan timeout, string? what)
    {
        for (var waited = TimeSpan.Zero; waited < timeout; waited += TimeSpan.FromMilliseconds(100))
        {
            if (condition())
                return;
            await Task.Delay(TimeSpan.FromMilliseconds(100), Clock).ConfigureAwait(false);
        }
        if (what is not null)
            throw new TimeoutException($"Timed out waiting for {what}.");
    }

    // Waits for the last pushes, checks both screens ended at the same revision, and returns the
    // timeline, failing on anything the hub refused the customer.
    private async Task<JsonArray> Settled()
    {
        // Let the last pushes land before the screens are compared.
        await Task.Delay(TimeSpan.FromMilliseconds(800), Clock).ConfigureAwait(false);
        if (_laptopScreen.Revision != _phoneScreen.Revision)
            throw new InvalidOperationException(
                $"{_scenario.Key}: the phone is at {_phoneScreen.Revision.ToString(CultureInfo.InvariantCulture)}, the laptop at {_laptopScreen.Revision.ToString(CultureInfo.InvariantCulture)}."
            );
        foreach (var refused in _outsiderSocket?.Problems ?? [])
            Timeline.Add(
                "outsider",
                new JsonObject { ["operation"] = "changed", ["payload"] = JsonNode.Parse(refused) }
            );
        var events = Timeline.Events();
        var problems = _laptopSocket
            .Problems.Concat(_phoneSocket.Problems)
            .Concat(
                events
                    .Where(e =>
                        string.Equals(
                            e?["kind"]?.GetValue<string>(),
                            "problem",
                            StringComparison.Ordinal
                        )
                    )
                    .Select(e => e?.ToJsonString() ?? "")
            )
            .ToList();
        if (problems.Count > 0)
            throw new InvalidOperationException($"{_scenario.Key}: {string.Join(" | ", problems)}");
        return events;
    }

    // The recording: the scenario, the cart as the shop priced it, and the timeline.
    private async Task<JsonObject> Written(
        IReadOnlyDictionary<string, (string Name, decimal Price)> catalogue,
        string instanceId,
        string runId
    )
    {
        var events = await Settled().ConfigureAwait(false);

        var lines = new JsonArray([
            .. _scenario.Cart.Select(p =>
                (JsonNode)
                    new JsonObject
                    {
                        ["sku"] = p.Sku,
                        ["name"] = catalogue[p.Sku].Name,
                        ["quantity"] = p.Quantity,
                        ["unitPrice"] = catalogue[p.Sku].Price,
                    }
            ),
        ]);
        return new JsonObject
        {
            ["key"] = _scenario.Key,
            ["title"] = _scenario.Title,
            ["caption"] = _scenario.Caption,
            ["end"] = _scenario.End,
            ["cart"] = new JsonObject
            {
                ["lines"] = lines,
                ["total"] = _scenario.Cart.Sum(p => catalogue[p.Sku].Price * p.Quantity),
            },
            ["injected"] = _scenario.Injected,
            ["instanceId"] = instanceId,
            ["runId"] = runId,
            ["orders"] = await OrdersOf().ConfigureAwait(false),
            ["decision"] = await DecisionOf(runId).ConfigureAwait(false),
            ["startedAt"] = Timeline.StartedAt.ToString("O", CultureInfo.InvariantCulture),
            ["events"] = events,
        };
    }

    // The fraud check as the run recorded it: the live rule's answer, the way the gate went on
    // it, and the candidate rule's answer beside it, with whether the two agreed.
    private async Task<JsonObject> DecisionOf(string runId)
    {
        var db = Shop.Database();
        await using (db.ConfigureAwait(false))
        {
            var rows = await db
                .Database.SqlQuery<DecisionRow>(
                    $"""
                    select d.question_key as "QuestionKey", d.answer::text as "Answer",
                           d.routes::text as "Routes", d.shadows::text as "Shadows"
                    from trax.decision d join trax.metadata m on m.id = d.metadata_id
                    where m.external_id = {runId}
                    """
                )
                .ToListAsync()
                .ConfigureAwait(false);
            if (rows.Count != 1)
                throw new InvalidOperationException(
                    $"{_scenario.Key}: the run recorded {rows.Count.ToString(CultureInfo.InvariantCulture)} decisions, not one."
                );
            var row = rows[0];
            var shadow = JsonNode.Parse(row.Shadows ?? "[]")?.AsArray().FirstOrDefault();
            return new JsonObject
            {
                ["question"] = row.QuestionKey,
                ["live"] = Probability(JsonNode.Parse(row.Answer ?? "null")),
                ["took"] = JsonNode
                    .Parse(row.Routes ?? "[]")
                    ?.AsArray()
                    .FirstOrDefault()
                    ?["track"]?.DeepClone(),
                ["candidate"] = Probability(shadow?["answer"]),
                ["agrees"] = shadow?["agrees"]?.DeepClone(),
            };
        }
    }

    private static JsonNode? Probability(JsonNode? answer) => answer?["probability"]?.DeepClone();

    // How many orders the shop holds for this customer, each with the payment it took.
    private async Task<int> OrdersOf()
    {
        var db = Shop.Database();
        await using (db.ConfigureAwait(false))
        {
            var customer = $"TraxJwt:{User}";
            return await db.Orders.CountAsync(o => o.CustomerId == customer).ConfigureAwait(false);
        }
    }
}
