---
title: "21.4 Test it"
description: "Chapter 21 of the Trax book, section 4: Test it."
type: tutorial
area: general
parent: "21. Staff decide returns"
grand_parent: The Trax book
nav_order: 4
snippet_context: none
follows: book/staff-decide-returns/the-staff-page
---

# 21.4 Test it

The scenarios run in memory first:

```bash
dotnet trax machine run --features features --machines machines/from-features
```

Beside the returns feature's lines, as before, the staff feature's:

```text
staff.feature:11 Staff see a customer's return the check could not decide  passed
staff.feature:15 Staff accept a return the check could not decide  passed
staff.feature:21 Staff refuse a return the check could not decide  passed
staff.feature:29 A return staff accept is accepted once its refund is scheduled  passed
staff.feature:38 A refund that cannot be scheduled leaves the return for staff  passed
staff.feature:46 A refund called off leaves the return for staff  passed
```

`dotnet test` runs the first three against the hub as well, with Bo signed in as staff: the
feature bindings mint each person a token with their actor's role.

Two things the scenarios cannot say are tested against the hub directly, through the documents the
storefront's manifest registers. Bo's page is pushed Ada's new return without reading the view again,
and Cy, another customer, neither reads Ada's return nor accepts it: the hub answers `NOT_FOUND`, as
it would for a return that does not exist.

`tests/Shopfront.Tests/IntegrationTests/StaffPageTests.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/StaffPageTests.cs
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shopfront.Auth;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Shopfront.Tests.IntegrationTests;

// What the staff page and the storefront see of each other's returns, sent as the pages send it:
// by the persisted ids in the client manifest. Bo's page is pushed Ada's new return without
// reading again; Cy, another customer, gets nothing of Ada's.
[TestFixture]
public class StaffPageTests
{
    private static readonly ClientManifest Manifest = ClientManifest.Read(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json"))
    );

    private WebApplicationFactory<Program>? _app;

    [SetUp]
    public async Task StartTheApplication()
    {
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
        if (_app is not null)
            await _app.DisposeAsync().ConfigureAwait(false);
    }

    private WebApplicationFactory<Program> App => _app.NotNull();

    private static string Token(string user, string role) =>
        DevJwt.Mint(user, role, TimeProvider.System);

    private static string Document(string operation) =>
        Manifest
            .Machines.Single(m => string.Equals(m.Id, "order-return", StringComparison.Ordinal))
            .Documents.Single(d => string.Equals(d.Operation, operation, StringComparison.Ordinal))
            .Id;

    private async Task<JsonElement> Send(string token, string id, object variables)
    {
        using var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client
            .PostAsJsonAsync("/trax/graphql", new { id, variables })
            .ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
    }

    private async Task<string> StartReturn(string token)
    {
        var body = await Send(token, Document("start"), new { requestId = $"s-{Guid.NewGuid():N}" })
            .ConfigureAwait(false);
        return body.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty("start")
            .GetProperty("id")
            .GetString()
            .NotNull();
    }

    [Test]
    public async Task TheStaffPage_IsPushedACustomersNewReturn_WithoutReadingAgain()
    {
        using var socket = await Subscribe(Token("bo", Roles.Staff));
        (await Next(socket)).Should().BeEmpty();

        var adas = await StartReturn(Token("ada", Roles.Customer));

        (await Next(socket)).Should().Equal(adas);
    }

    [Test]
    public async Task AnotherCustomer_GetsNothingOfAdasReturn_AndCannotDecideIt()
    {
        var adas = await StartReturn(Token("ada", Roles.Customer));
        var cy = Token("cy", Roles.Customer);

        var got = await Send(cy, Document("get"), new { id = adas });
        got.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty("get")
            .ValueKind.Should()
            .Be(JsonValueKind.Null);

        var accepted = await Send(cy, Document("accept"), new { id = adas, requestId = "a" });
        accepted
            .GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty("accept")
            .GetProperty("problem")
            .GetProperty("code")
            .GetString()
            .Should()
            .Be("NOT_FOUND");
    }

    // Opens the hub's socket as the storefront does, with the token in the connection's payload,
    // and subscribes to the returns view's push.
    private async Task<WebSocket> Subscribe(string token)
    {
        var client = App.Server.CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        var socket = await client
            .ConnectAsync(new Uri(App.Server.BaseAddress, "/trax/graphql"), CancellationToken.None)
            .ConfigureAwait(false);
        await Write(socket, new { type = "connection_init", payload = new { authToken = token } })
            .ConfigureAwait(false);
        (await Read(socket).ConfigureAwait(false))
            .GetProperty("type")
            .GetString()
            .Should()
            .Be("connection_ack");
        var push = Manifest.ViewPushes.Single(p =>
            string.Equals(p.Operation, "returns", StringComparison.Ordinal)
        );
        await Write(
                socket,
                new
                {
                    id = "returns",
                    type = "subscribe",
                    payload = new { id = push.Id, variables = new { } },
                }
            )
            .ConfigureAwait(false);
        return socket;
    }

    // The ids of the returns in the next push of the view.
    private static async Task<List<string?>> Next(WebSocket socket)
    {
        var message = await Read(socket).ConfigureAwait(false);
        message.GetProperty("type").GetString().Should().Be("next", message.GetRawText());
        return message
            .GetProperty("payload")
            .GetProperty("data")
            .GetProperty("returnsViewChanged")
            .GetProperty("orderReturn")
            .EnumerateArray()
            .Select(r => r.GetProperty("id").GetString())
            .ToList();
    }

    private static Task Write(WebSocket socket, object message) =>
        socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message),
            WebSocketMessageType.Text,
            endOfMessage: true,
            CancellationToken.None
        );

    private static async Task<JsonElement> Read(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var buffer = new byte[64 * 1024];
        var text = new StringBuilder();
        WebSocketReceiveResult received;
        do
        {
            received = await socket
                .ReceiveAsync(buffer, timeout.Token)
                .ConfigureAwait(false);
            text.Append(Encoding.UTF8.GetString(buffer, 0, received.Count));
        } while (!received.EndOfMessage);
        using var document = JsonDocument.Parse(text.ToString());
        return document.RootElement.Clone();
    }
}
```

```bash
dotnet test
```

Every test passes, beside the earlier chapters'.

## What we have

The shop has a staff side. Staff see every order and every return as it changes, and decide the
returns the check left; customers see only their own. Who may read and move a return is in the
features, a line each, and the hub refuses everything else.

## SDK Reference

> [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings) | [Views](/docs/sdk-reference/graphql-api/views)

---

Next: [22. A support agent](/docs/book/a-support-agent)
