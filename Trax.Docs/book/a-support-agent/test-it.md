---
title: "22.3 Test it"
description: "Chapter 22 of the Trax book, section 3: Test it."
type: tutorial
area: general
parent: "22. A support agent"
grand_parent: The Trax book
nav_order: 3
snippet_context: none
follows: book/a-support-agent/the-agent
---

# 22.3 Test it

The scenarios run in memory first:

```bash
dotnet trax machine run --features features --machines machines/from-features
```

The support feature's lines:

```text
support.feature:12 The agent fills in a return from the customer's email  passed
support.feature:17 The agent sends a return with a reason to be checked  passed
support.feature:22 The agent cannot send a return with no reason  passed
support.feature:28 The agent may not accept a return  passed
support.feature:35 Staff accept a return the agent sent and the check could not decide  passed
```

`dotnet test` runs the first four against the hub too, with Sam signed in as the support agent.

The agent's own tests run it against the hub, signed in with its role: it fills in and sends a
return from an email with a reason, it is refused one whose email gives none with the feature's
message, and it is refused accepting one.

`tests/Shopfront.Tests/IntegrationTests/SupportAgentTests.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/SupportAgentTests.cs
using Microsoft.AspNetCore.Hosting;
using Shopfront.Auth;
using Shopfront.Tests.Agent;
using Shopfront.Tests.Generated;

namespace Shopfront.Tests.IntegrationTests;

// The support agent against the hub, signed in with its own role. It fills in and sends Ada's
// return from her email; a return her email gives no reason for is refused with the feature's
// message; and accepting one is not its to do.
public class SupportAgentTests : ShopHubTests
{
    private const string AnOrder = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";

    private StringWriter _log = new();

    // As deployed: only registered documents run.
    protected override void ConfigureHost(IWebHostBuilder host)
    {
        base.ConfigureHost(host);
        host.UseSetting("PersistedOperations:Require", "true");
    }

    [SetUp]
    public void NewLog() => _log = new StringWriter();

    [TearDown]
    public async ValueTask WriteTheLog()
    {
        await TestContext.Out.WriteAsync(_log.ToString()).ConfigureAwait(false);
        await _log.DisposeAsync().ConfigureAwait(false);
    }

    // Ada starts a return on the storefront; her email says the rest.
    private async Task<Guid> AdaStartsAReturn() =>
        (
            await Shop("ada", Roles.Customer)
                .OrderReturn.StartAsync(requestId: $"s-{Guid.NewGuid():N}")
                .ConfigureAwait(false)
        )
            .Data
            ?.Id
        ?? throw new InvalidOperationException("The return did not start.");

    private SupportAgent Agent() => new(Shop("sam", Roles.SupportAgent), _log);

    [Test]
    public async Task AnEmailWithAReason_IsFilledInAndSentToBeChecked()
    {
        var id = await AdaStartsAReturn();

        var move = await Agent().Handle(new CustomerEmail(id, AnOrder, "It arrived broken"));

        move.Should().Be(new Move(OrderReturnMachineState.Checking, Problem: null, Message: null));
        _log.ToString()
            .Should()
            .Be($"return {id}: describe ok, Draft\nreturn {id}: send ok, Checking\n");
    }

    [Test]
    public async Task AnEmailWithNoReason_IsRefusedWithTheFeaturesMessage()
    {
        var id = await AdaStartsAReturn();

        var move = await Agent().Handle(new CustomerEmail(id, AnOrder, Why: null));

        move.Should()
            .Be(new Move(State: null, RefusalCode.GuardFailed, "Say why you are sending it back."));
    }

    [Test]
    public async Task TheAgent_IsNotAllowedToAcceptAReturn()
    {
        var id = await AdaStartsAReturn();

        var move = await Agent().Fire("accept", id);

        move.Problem.Should().Be(RefusalCode.Forbidden);
    }
}
```

```bash
dotnet test
```

Every test passes, beside the earlier chapters'.

## What we have

The shop has a support agent. It fills in and sends customers' returns from their emails, and it
cannot do more: the features grant it two moves, the hub refuses the rest, and staff decide what
the check cannot. That is the end of the book.

## SDK Reference

> [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings) | [Lexicon](/docs/reference/lexicon)

---

That is the end of the book. [Back to the contents](/docs/book).
