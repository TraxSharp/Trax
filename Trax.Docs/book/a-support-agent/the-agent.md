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

It sends through the tests' generated client, so it sends the same persisted documents the
storefront does, by their ids in the client manifest, and it reports in short status lines, one
per move.

An email names the return the customer started, the order, and why, if it says:

`tests/Shopfront.Tests/Agent/CustomerEmail.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/Agent/CustomerEmail.cs
namespace Shopfront.Tests.Agent;

// An email from a customer about a return they started: which return, which order, and what they
// wrote. Why is null when the email does not say.
internal sealed record CustomerEmail(Guid ReturnId, string OrderId, string? Why);
```

`tests/Shopfront.Tests/Agent/Move.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/Agent/Move.cs
using Shopfront.Tests.Generated;

namespace Shopfront.Tests.Agent;

// What one of the agent's moves did: the state it reached, or the hub's refusal.
internal sealed record Move(OrderReturnMachineState? State, RefusalCode? Problem, string? Message);
```

`tests/Shopfront.Tests/Agent/SupportAgent.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/Agent/SupportAgent.cs
using Shopfront.Tests.Generated;
using Trax.Client;

namespace Shopfront.Tests.Agent;

// A scripted stand-in for the support agent. It reads a customer's email, fills in their return
// and sends it, signed in with the SupportAgent role, through the storefront's generated client.
// A real shop puts a model where it reads the email; the hub holds either to the moves the
// features grant the agent. It reports what it did in terse status lines.
internal sealed class SupportAgent(ShopClient hub, TextWriter log)
{
    public async Task<Move> Handle(CustomerEmail email)
    {
        if (email.Why is { } why)
        {
            var described = await Fire(
                    "describe",
                    email.ReturnId,
                    new OrderReturnDescribeInput { OrderId = email.OrderId, Reason = why }
                )
                .ConfigureAwait(false);
            if (described.Problem is not null)
                return described;
        }
        return await Fire("send", email.ReturnId).ConfigureAwait(false);
    }

    // Fires one of the return's triggers; logs and returns the state it reached or the refusal.
    public async Task<Move> Fire(
        string trigger,
        Guid returnId,
        OrderReturnDescribeInput? input = null
    )
    {
        var returns = hub.OrderReturn;
        var requestId = $"agent-{Guid.NewGuid():N}";
        var answer = trigger switch
        {
            "describe" => await returns
                .DescribeAsync(returnId, input ?? new OrderReturnDescribeInput(), requestId)
                .ConfigureAwait(false),
            "send" => await returns.SendAsync(returnId, requestId).ConfigureAwait(false),
            "accept" => await returns.AcceptAsync(returnId, requestId).ConfigureAwait(false),
            _ => throw new ArgumentException(
                $"The agent has no trigger {trigger}.",
                nameof(trigger)
            ),
        };
        var move = Of(answer);
        await log.WriteLineAsync(
                move.Problem is null
                    ? $"return {returnId}: {trigger} ok, {move.State}"
                    : $"return {returnId}: {trigger} refused {move.Problem}: {move.Message}"
            )
            .ConfigureAwait(false);
        return move;
    }

    private static Move Of(TraxAnswer<OrderReturnSnapshot> answer) =>
        answer.Data?.Problem is { } problem
            ? new Move(State: null, problem.Code, problem.Message)
            : new Move(
                answer.Data?.State ?? throw new InvalidOperationException(answer.Message),
                Problem: null,
                Message: null
            );
}
```

The agent lives in `tests/` because the book has no mail server to read from. A shop runs it as a
process of its own, with a token for the `SupportAgent` role from the identity provider the hub
trusts, and the same two moves.

## SDK Reference

> [Persisted operations](/docs/api/persisted-operations) | [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest)

---

Next: [22.3 Test it](/docs/book/a-support-agent/test-it)
