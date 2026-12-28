using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Shopfront.Auth;
using Shopfront.Data.Models;

namespace ShopfrontRecordings;

// Ada's return, filled in and sent by the support agent. Ada starts the return on the storefront
// and writes to support. Sam, signed in with the SupportAgent role, fills it in from her email,
// tries to accept it, which only staff may, and sends it. The hub runs alone until then, so the
// check waits in Postgres and every screen is read while the return is being checked; then the
// worker starts and runs the check. After each move the recorder reads what Ada and Bo, a member of
// staff, see in the returns view, and the reads of Ada's return the hub recorded.
internal static class AgentTake
{
    public const string Customer = "ada";
    public const string Agent = "sam";
    public const string Staff = "bo";

    // The order Ada writes about, as the book's support scenarios name it. The database is new for
    // each run, so the order can keep the same id.
    public static readonly Guid OrderId = Guid.Parse(
        "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45",
        CultureInfo.InvariantCulture
    );

    public const string Why = "It arrived broken";

    private static readonly TimeProvider Clock = TimeProvider.System;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    public static async Task<JsonObject> Record(PersistedDocuments documents)
    {
        var shop = await Shop.Start(worker: false).ConfigureAwait(false);
        await using (shop.ConfigureAwait(false))
        {
            await PlaceTheOrder().ConfigureAwait(false);
            using var ada = await Storefront
                .SignIn(shop.Hub, Customer, Roles.Customer)
                .ConfigureAwait(false);
            using var sam = await Storefront
                .SignIn(shop.Hub, Agent, Roles.SupportAgent)
                .ConfigureAwait(false);
            using var bo = await Storefront
                .SignIn(shop.Hub, Staff, Roles.Staff)
                .ConfigureAwait(false);
            var screens = new Screens(documents, ada, bo);
            var moves = new JsonArray();

            var started = await Fire(ada, documents, "start", new { requestId = "agent-start" })
                .ConfigureAwait(false);
            var id = started.GetProperty("id").GetGuid();
            moves.Add(await Move("Ada", "start", started, screens, id).ConfigureAwait(false));

            var described = await Fire(
                    sam,
                    documents,
                    "describe",
                    new
                    {
                        id,
                        input = new
                        {
                            orderId = OrderId.ToString("D", CultureInfo.InvariantCulture),
                            reason = Why,
                        },
                        requestId = "agent-describe",
                    }
                )
                .ConfigureAwait(false);
            moves.Add(await Move("Sam", "describe", described, screens, id).ConfigureAwait(false));

            var accepted = await Fire(
                    sam,
                    documents,
                    "accept",
                    new { id, requestId = "agent-accept" }
                )
                .ConfigureAwait(false);
            moves.Add(await Move("Sam", "accept", accepted, screens, id).ConfigureAwait(false));

            var sent = await Fire(sam, documents, "send", new { id, requestId = "agent-send" })
                .ConfigureAwait(false);
            moves.Add(await Move("Sam", "send", sent, screens, id).ConfigureAwait(false));

            await shop.StartWorker().ConfigureAwait(false);
            var settled = await Settled(ada, documents, id).ConfigureAwait(false);
            moves.Add(await Move("the shop", "check", settled, screens, id).ConfigureAwait(false));

            return new JsonObject { ["moves"] = moves };
        }
    }

    // One move: who made it, what they sent, what the hub answered, and then what each screen shows
    // and what the hub has recorded.
    private static async Task<JsonObject> Move(
        string by,
        string operation,
        JsonElement answer,
        Screens screens,
        Guid id
    )
    {
        var problem =
            answer.TryGetProperty("problem", out var p) && p.ValueKind == JsonValueKind.Object
                ? new JsonObject
                {
                    ["code"] = p.GetProperty("code").GetString(),
                    ["message"] = p.GetProperty("message").GetString(),
                }
                : null;
        var state = problem is null ? answer.GetProperty("state").GetString() : null;
        return new JsonObject
        {
            ["by"] = by,
            ["operation"] = operation,
            ["answer"] = new JsonObject { ["state"] = state, ["problem"] = problem },
            ["return"] = await screens.Held(id).ConfigureAwait(false),
            ["views"] = new JsonObject
            {
                ["Ada"] = await screens.Ada().ConfigureAwait(false),
                ["Bo"] = await screens.Bo().ConfigureAwait(false),
            },
            ["reads"] = await Reads(id).ConfigureAwait(false),
        };
    }

    // The reads of the return by anyone but Ada, oldest first, as the hub wrote them to
    // trax.machine_read: who, and how.
    private static async Task<JsonArray> Reads(Guid id)
    {
        var db = Shop.Database();
        await using (db.ConfigureAwait(false))
        {
            var rows = await db
                .Database.SqlQuery<ReadRow>(
                    $"select reader_key as \"Reader\", via as \"Via\" from trax.machine_read where instance_id = {id} order by id"
                )
                .ToListAsync()
                .ConfigureAwait(false);
            return new JsonArray([
                .. rows.Select(r =>
                    (JsonNode)new JsonObject { ["reader"] = Name(r.Reader), ["via"] = r.Via }
                ),
            ]);
        }
    }

    private static string Name(string key) =>
        key switch
        {
            "TraxJwt:" + Agent => "Sam",
            "TraxJwt:" + Staff => "Bo",
            "TraxJwt:" + Customer => "Ada",
            _ => throw new InvalidOperationException($"An unexpected reader: {key}."),
        };

    private sealed class ReadRow
    {
        public string Reader { get; init; } = "";

        public string Via { get; init; } = "";
    }

    // One mug, paid for, as the checkout leaves an order: the order Ada's email is about. Written
    // straight to the database; the checkout is recorded on its own.
    private static async Task PlaceTheOrder()
    {
        var db = Shop.Database();
        await using (db.ConfigureAwait(false))
        {
            var mug = await db.Products.SingleAsync(p => p.Sku == "MUG").ConfigureAwait(false);
            db.Orders.Add(
                new Order
                {
                    Id = OrderId,
                    CustomerId = $"TraxJwt:{Customer}",
                    Total = mug.Price,
                    TransactionId = "tx_agent_recording",
                    PlacedAt = Clock.GetUtcNow().UtcDateTime,
                }
            );
            await db.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    // Sends one of the return's documents and gives back its answer, refusals included; GraphQL
    // errors fail the recording.
    private static async Task<JsonElement> Fire(
        Storefront caller,
        PersistedDocuments documents,
        string operation,
        object variables
    )
    {
        var response = await caller
            .Send(documents.Return(operation), variables)
            .ConfigureAwait(false);
        if (response.TryGetProperty("errors", out var errors))
            throw new InvalidOperationException($"return {operation}: {errors.GetRawText()}");
        return response
            .GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty(operation);
    }

    // Ada's return once the check has moved it on from Checking, as her get reads it.
    private static async Task<JsonElement> Settled(
        Storefront ada,
        PersistedDocuments documents,
        Guid id
    )
    {
        var start = Clock.GetTimestamp();
        while (Clock.GetElapsedTime(start) < Deadline)
        {
            var current = await Fire(ada, documents, "get", new { id }).ConfigureAwait(false);
            if (
                current.ValueKind == JsonValueKind.Object
                && !string.Equals(
                    current.GetProperty("state").GetString(),
                    "Checking",
                    StringComparison.Ordinal
                )
            )
                return current;
            await Task.Delay(TimeSpan.FromMilliseconds(250), Clock).ConfigureAwait(false);
        }
        throw new TimeoutException("The check did not finish in time.");
    }

    // What Ada and Bo see: each one's returns view, every row they may read.
    private sealed class Screens(PersistedDocuments documents, Storefront ada, Storefront bo)
    {
        public Task<JsonArray> Ada() => Rows(ada);

        public Task<JsonArray> Bo() => Rows(bo);

        // The return as the hub holds it, read as its owner: its state and its reason.
        public async Task<JsonObject> Held(Guid id)
        {
            var response = await ada.Send(documents.Return("get"), new { id })
                .ConfigureAwait(false);
            if (response.TryGetProperty("errors", out var errors))
                throw new InvalidOperationException($"return get: {errors.GetRawText()}");
            var held = response
                .GetProperty("data")
                .GetProperty("machines")
                .GetProperty("orderReturn")
                .GetProperty("get");
            return new JsonObject
            {
                ["state"] = held.GetProperty("state").GetString(),
                ["reason"] = held.GetProperty("context").GetProperty("reason").GetString(),
            };
        }

        private async Task<JsonArray> Rows(Storefront screen)
        {
            var response = await screen.Send(documents.Returns, new { }).ConfigureAwait(false);
            if (response.TryGetProperty("errors", out var errors))
                throw new InvalidOperationException($"returns view: {errors.GetRawText()}");
            return new JsonArray([
                .. response
                    .GetProperty("data")
                    .GetProperty("views")
                    .GetProperty("returns")
                    .GetProperty("orderReturn")
                    .EnumerateArray()
                    .Select(r =>
                        (JsonNode)
                            new JsonObject
                            {
                                ["status"] = r.GetProperty("status").GetString(),
                                ["reason"] = r.GetProperty("reason").GetString(),
                            }
                    ),
            ]);
        }
    }
}
