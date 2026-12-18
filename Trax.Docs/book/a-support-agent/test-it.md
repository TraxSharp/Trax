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
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shopfront.Auth;
using Shopfront.Tests.Agent;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Shopfront.Tests.IntegrationTests;

// The support agent against the hub, signed in with its own role. It fills in and sends Ada's
// return from her email; a return her email gives no reason for is refused with the feature's
// message; and accepting one is not its to do.
[TestFixture]
public class SupportAgentTests
{
    private const string AnOrder = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";

    private static readonly ClientManifest Manifest = ClientManifest.Read(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json"))
    );

    private WebApplicationFactory<Program>? _app;
    private StringWriter _log = new();

    [SetUp]
    public async Task StartTheApplication()
    {
        _log = new StringWriter();
        await TestDatabase.Reset();
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.ConnectionString)
                .UseSetting("PersistedOperations:Require", "true")
        );
    }

    [TearDown]
    public async ValueTask StopTheApplication()
    {
        await TestContext.Out.WriteAsync(_log.ToString()).ConfigureAwait(false);
        await _log.DisposeAsync().ConfigureAwait(false);
        if (_app is not null)
            await _app.DisposeAsync().ConfigureAwait(false);
    }

    private HttpClient SignedIn(string user, string role)
    {
        var client = _app.NotNull().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            DevJwt.Mint(user, role, TimeProvider.System)
        );
        return client;
    }

    // Ada starts a return on the storefront; her email says the rest.
    private async Task<string> AdaStartsAReturn()
    {
        using var ada = SignedIn("ada", Roles.Customer);
        var start = Manifest
            .Machines.Single(m => string.Equals(m.Id, "order-return", StringComparison.Ordinal))
            .Documents.Single(d => string.Equals(d.Operation, "start", StringComparison.Ordinal))
            .Id;
        var response = await ada.PostAsJsonAsync(
                "/trax/graphql",
                new { id = start, variables = new { requestId = $"s-{Guid.NewGuid():N}" } }
            )
            .ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        return body.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty("start")
            .GetProperty("id")
            .GetString()
            .NotNull();
    }

    private SupportAgent Agent(HttpClient hub) => new(hub, Manifest, _log);

    [Test]
    public async Task AnEmailWithAReason_IsFilledInAndSentToBeChecked()
    {
        var id = await AdaStartsAReturn();
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await Agent(hub).Handle(new CustomerEmail(id, AnOrder, "It arrived broken"));

        move.Should().Be(new Move("Checking", Problem: null, Message: null));
        _log.ToString()
            .Should()
            .Be($"return {id}: describe ok, Draft\nreturn {id}: send ok, Checking\n");
    }

    [Test]
    public async Task AnEmailWithNoReason_IsRefusedWithTheFeaturesMessage()
    {
        var id = await AdaStartsAReturn();
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await Agent(hub).Handle(new CustomerEmail(id, AnOrder, Why: null));

        move.Should()
            .Be(new Move(State: null, "GUARD_FAILED", "Say why you are sending it back."));
    }

    [Test]
    public async Task TheAgent_IsNotAllowedToAcceptAReturn()
    {
        var id = await AdaStartsAReturn();
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await Agent(hub).Fire("accept", id);

        move.Problem.Should().Be("FORBIDDEN");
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
