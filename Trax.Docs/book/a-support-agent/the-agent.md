---
title: "22.2 The agent"
description: "Chapter 22 of the Trax book, section 2: a scripted support agent that reads an email and fills in and sends the customer's return."
type: tutorial
area: general
parent: "22. A support agent"
grand_parent: The Trax book
nav_order: 2
snippet_context: none
follows: book/a-support-agent/the-agent-in-the-features
---

# 22.2 The agent

The agent here is scripted: it takes the reason from the email as the customer wrote it. A real
shop asks a model to read the email, and the rest stays the same. Either way it can only send what
the hub lets the `SupportAgent` role send, so a model that misreads an email cannot accept a return
or touch one the features do not grant it.

It sends the same persisted documents the storefront does, by their ids in the client manifest, and
it reports in short status lines, one per move.

An email names the return the customer started, the order, and why, if it says:

`tests/Shopfront.Tests/Agent/CustomerEmail.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/Agent/CustomerEmail.cs
namespace Shopfront.Tests.Agent;

// An email from a customer about a return they started: which return, which order, and what they
// wrote. Why is null when the email does not say.
internal sealed record CustomerEmail(string ReturnId, string OrderId, string? Why);
```

`tests/Shopfront.Tests/Agent/Move.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/Agent/Move.cs
namespace Shopfront.Tests.Agent;

// What one of the agent's moves did: the state it reached, or the hub's refusal.
internal sealed record Move(string? State, string? Problem, string? Message);
```

`tests/Shopfront.Tests/Agent/SupportAgent.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/Agent/SupportAgent.cs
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
```

The agent lives in `tests/` because the book has no mail server to read from. A shop runs it as a
process of its own, with a token for the `SupportAgent` role from the identity provider the hub
trusts, and the same two moves.

## SDK Reference

> [Persisted operations](/docs/api/persisted-operations) | [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest)

---

Next: [22.3 Test it](/docs/book/a-support-agent/test-it)
