using System.Net.Http.Json;
using System.Text.Json;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Shopfront.Tests.Agent;

// A scripted stand-in for the support agent. It reads a customer's email, fills in their return
// and sends it, signed in with the SupportAgent role, by the persisted ids the storefront's
// manifest registers. A real shop puts a model where it reads the email; the hub holds either to
// the moves the features grant the agent. It reports what it did in terse status lines.
internal sealed class SupportAgent(HttpClient hub, ClientManifest manifest, TextWriter log)
{
    public async Task<Move> Handle(CustomerEmail email)
    {
        if (email.Why is { } why)
        {
            var described = await Fire(
                    "describe",
                    email.ReturnId,
                    new { orderId = email.OrderId, reason = why }
                )
                .ConfigureAwait(false);
            if (described.Problem is not null)
                return described;
        }
        return await Fire("send", email.ReturnId).ConfigureAwait(false);
    }

    // Fires one of the return's triggers; logs and returns the state it reached or the refusal.
    public async Task<Move> Fire(string trigger, string returnId, object? input = null)
    {
        var id = manifest
            .Machines.Single(m => string.Equals(m.Id, "order-return", StringComparison.Ordinal))
            .Documents.Single(d => string.Equals(d.Operation, trigger, StringComparison.Ordinal))
            .Id;
        var requestId = $"agent-{Guid.NewGuid():N}";
        object variables = input is null
            ? new { id = returnId, requestId }
            : new { id = returnId, input, requestId };
        var response = await hub.PostAsJsonAsync("/trax/graphql", new { id, variables })
            .ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        var result = body.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty(trigger);
        var move = result.GetProperty("problem") is { ValueKind: JsonValueKind.Object } problem
            ? new Move(
                State: null,
                problem.GetProperty("code").GetString(),
                problem.GetProperty("message").GetString()
            )
            : new Move(
                result.GetProperty("state").GetString().NotNull(),
                Problem: null,
                Message: null
            );
        await log.WriteLineAsync(
                move.Problem is null
                    ? $"return {returnId}: {trigger} ok, {move.State}"
                    : $"return {returnId}: {trigger} refused {move.Problem}: {move.Message}"
            )
            .ConfigureAwait(false);
        return move;
    }
}
