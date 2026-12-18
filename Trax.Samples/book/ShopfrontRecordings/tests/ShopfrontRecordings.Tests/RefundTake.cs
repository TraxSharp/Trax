using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shopfront.Data.Models;
using Shopfront.Mail;
using Shopfront.Payments;
using Shopfront.Trains.RefundReturn;

namespace ShopfrontRecordings;

// A returned mug refunded through two failures. The customer sends the return from the
// storefront; the check accepts it and schedules the refund on the worker, with two retries. The
// worker's fake payment provider times out on the first refund, so the first attempt fails
// before its checkpoint and its retry runs from the top, the answers replayed. Its fake mailer
// fails the first email, so the second attempt fails after its checkpoint and the last retry
// sends only the email. Everything is read afterwards the way the operations console reads it:
// each attempt, its steps with the times the hub wrote down, and its recorded decisions.
internal static class RefundTake
{
    public const string Customer = "refund-ada";
    public const string Reason = "The mug arrived broken.";

    private static readonly TimeProvider Clock = TimeProvider.System;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(120);
    private static readonly string TrainName =
        typeof(IRefundReturnTrain).FullName ?? nameof(IRefundReturnTrain);

    public static async Task<JsonObject> Record(Shop shop, PersistedDocuments documents)
    {
        var (orderId, paid) = await PlaceTheOrder().ConfigureAwait(false);
        var payments = shop.WorkerServices.GetRequiredService<FakePaymentProvider>();
        var mailer = shop.WorkerServices.GetRequiredService<FakeCustomerMailer>();
        payments.NextRefundTimesOut = true;
        mailer.NextSendFails = true;

        using var customer = await Storefront.SignIn(shop.Hub, Customer).ConfigureAwait(false);
        using var operations = await Operations.SignIn(shop.Hub, "lin").ConfigureAwait(false);
        var startedAt = Clock.GetUtcNow();
        await SendTheReturn(customer, documents, orderId).ConfigureAwait(false);

        var rows = await Settled(operations).ConfigureAwait(false);
        var attempts = new JsonArray();
        foreach (var row in rows)
        {
            var id = row.GetProperty("id").GetInt64();
            var detail = await operations.ExecutionDetail(id).ConfigureAwait(false);
            var steps = await operations.JunctionRuns(id).ConfigureAwait(false);
            var decisions = await operations.Decisions(id).ConfigureAwait(false);
            attempts.Add(
                new JsonObject
                {
                    ["row"] = JsonNode.Parse(row.GetRawText()),
                    ["replayDecisionsOf"] = Long(detail, "replayDecisionsOf"),
                    ["replayAbandoned"] =
                        detail.TryGetProperty("replayAbandoned", out var abandoned)
                        && abandoned.ValueKind == JsonValueKind.True,
                    ["steps"] = JsonNode.Parse(steps.GetRawText()),
                    ["decisions"] = JsonNode.Parse(decisions.GetProperty("items").GetRawText()),
                }
            );
        }

        return new JsonObject
        {
            ["startedAt"] = startedAt.ToString("O", CultureInfo.InvariantCulture),
            ["trainName"] = TrainName,
            ["maxRetries"] = 2,
            ["paid"] = paid,
            ["reason"] = Reason,
            ["refunds"] = payments.Refunds,
            ["attempts"] = attempts,
        };
    }

    // One mug, paid for, as the checkout leaves an order. The order is written straight to the
    // database: the checkout is recorded on its own.
    private static async Task<(Guid OrderId, decimal Paid)> PlaceTheOrder()
    {
        var db = Shop.Database();
        await using (db.ConfigureAwait(false))
        {
            var mug = await db.Products.SingleAsync(p => p.Sku == "MUG").ConfigureAwait(false);
            var order = new Order
            {
                Id = Guid.NewGuid(),
                CustomerId = $"TraxJwt:{Customer}",
                Total = mug.Price,
                TransactionId = "tx_refund_recording",
                PlacedAt = Clock.GetUtcNow().UtcDateTime,
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync().ConfigureAwait(false);
            return (order.Id, order.Total);
        }
    }

    // The storefront's return form: open a return, say which order and why, and send it.
    private static async Task SendTheReturn(
        Storefront customer,
        PersistedDocuments documents,
        Guid orderId
    )
    {
        var started = await Command(
                customer,
                documents,
                "start",
                new { requestId = "return-start" }
            )
            .ConfigureAwait(false);
        var id = started.GetProperty("id").GetString();
        await Command(
                customer,
                documents,
                "describe",
                new
                {
                    id,
                    input = new
                    {
                        orderId = orderId.ToString("D", CultureInfo.InvariantCulture),
                        reason = Reason,
                    },
                    requestId = "return-describe",
                }
            )
            .ConfigureAwait(false);
        await Command(customer, documents, "send", new { id, requestId = "return-send" })
            .ConfigureAwait(false);
    }

    private static async Task<JsonElement> Command(
        Storefront customer,
        PersistedDocuments documents,
        string operation,
        object variables
    )
    {
        var response = await customer
            .Send(documents.Return(operation), variables)
            .ConfigureAwait(false);
        if (response.TryGetProperty("errors", out var errors))
            throw new InvalidOperationException($"return {operation}: {errors.GetRawText()}");
        var answer = response
            .GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty(operation);
        if (
            answer.TryGetProperty("problem", out var problem)
            && problem.ValueKind == JsonValueKind.Object
        )
            throw new InvalidOperationException($"return {operation}: {problem.GetRawText()}");
        return answer;
    }

    // The refund's attempts, oldest first, once one has completed. Fails when the refund gives up
    // or the deadline passes.
    private static async Task<List<JsonElement>> Settled(Operations operations)
    {
        var start = Clock.GetTimestamp();
        while (Clock.GetElapsedTime(start) < Deadline)
        {
            var executions = await operations.Executions(TrainName).ConfigureAwait(false);
            var rows = executions
                .GetProperty("items")
                .EnumerateArray()
                .OrderBy(r => r.GetProperty("id").GetInt64())
                .ToList();
            var states = rows.Select(r => r.GetProperty("trainState").GetString()).ToList();
            if (states.Contains("COMPLETED", StringComparer.Ordinal))
                return rows;
            if (
                rows.Count > 2
                && states.TrueForAll(s => string.Equals(s, "FAILED", StringComparison.Ordinal))
            )
                throw new InvalidOperationException("The refund failed on every attempt.");
            await Task.Delay(TimeSpan.FromMilliseconds(250), Clock).ConfigureAwait(false);
        }
        throw new TimeoutException("The refund did not complete in time.");
    }

    private static JsonNode? Long(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? JsonValue.Create(value.GetInt64())
            : null;
}
