---
title: "17.9 Test it"
description: "Chapter 17 of the Trax book, section 9: Test it."
type: tutorial
area: general
parent: "17. A generated client"
grand_parent: The Trax book
nav_order: 9
snippet_context: none
follows: book/a-generated-client/keep-it-current
---

# 17.9 Test it

The hub's tests start it, and it now reads `trax.documents.json` as it starts, so a document the hub
refuses fails every host test. They can also stop writing GraphQL by hand. `trax client` writes a
C# client from the same manifest and documents, for the tests to call the hub the way the page does.
Add the package it is built on and generate it, from `web/`:

```bash
dotnet add ../tests/Shopfront.Tests package Trax.Client
dotnet trax client --target dotnet --manifest src/trax/manifest.json --documents 'src/graphql/*.graphql' \
  --name Shop --namespace Shopfront.Tests.Generated --out ../tests/Shopfront.Tests/Generated
```

It writes `ShopClient`, with a method per document and a client per machine, the types they take
and answer, and its own copy of `trax.documents.json`. Like the storefront's, it is committed and
regenerated with `--check` in CI. Every method sends the document by the id the hub registered and
answers a `TraxAnswer`: the data, or the errors with their codes.

The hub fixture hands out the client, signed in or not.

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/ShopHubTests.cs
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Shopfront.Tests.Generated;
using Trax.Api.Auth.Jwt;
using Trax.Api.GraphQL.Testing;
using Trax.Client;

namespace Shopfront.Tests.IntegrationTests;

// A hub for each test: the shop's own Program, in Development, on the tests' database, which is
// migrated anew first. Its callers sign in with tokens from the hub's own Development issuer.
public abstract class ShopHubTests : TraxHubTests<Program>
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    protected override string IssueToken(string user, IReadOnlyList<string> roles) =>
        Hub.Services.GetRequiredService<TraxDevTokenIssuer>().Mint(user, [.. roles]);

    protected override void ConfigureHost(IWebHostBuilder host) =>
        host.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Shopfront", TestDatabase.ConnectionString);

    // The client trax client generates from the storefront's manifest, signed in as user with role:
    // every document goes by the id the hub registered.
    private protected ShopClient Shop(string user, string role) => Client(Hub.As(user, role));

    // The same client, signed in as no one.
    private protected ShopClient AnonymousShop() => Client(Hub.Anonymous());

    // The test server's handler is not one the transport can read; the hub answers /trax/graphql
    // without a redirect.
    private static ShopClient Client(HttpClient http) =>
        new(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = http,
                    Endpoint = new Uri("/trax/graphql", UriKind.Relative),
                    HandlerFollowsNoRedirects = true,
                }
            )
        );
}
```

The host tests call it in place of the text they sent. Two keep a document of their own: the
storefront reads no order's owner and never asks for run progress by hand, so those stay text,
which the tests' Development hub still runs.

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/HostTests.cs
using System.Text.Json;
using Shopfront.Auth;
using Shopfront.Tests.Generated;
using Trax.Client;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

public class HostTests : ShopHubTests
{
    private const string Orders = "{ discover { orders { nodes { customerId total } } } }";

    private static PlaceOrderInput Order(string sku, string paymentToken = "tok_visa") =>
        new()
        {
            PaymentToken = paymentToken,
            Lines = [new OrderLineInput { Sku = sku, Quantity = 1 }],
        };

    private static IEnumerable<string?> Codes(TraxAnswer<PlaceOrderResult> answer) =>
        answer.Errors.Select(e => e.Code);

    [Test]
    public async Task Products_Anonymous_ListsTheCatalogue()
    {
        var catalogue = await AnonymousShop().CatalogueAsync();

        catalogue
            .Data.NotNull()
            .Nodes.NotNull()
            .Select(p => p.Sku)
            .Should()
            .Equal("CAP", "MUG", "TEE");
    }

    [Test]
    public async Task PlaceOrder_Anonymous_IsNotAuthorized()
    {
        var answer = await AnonymousShop().PlaceOrderAsync(Order("MUG"));

        Codes(answer).Should().Contain("TRAX_AUTHORIZATION");
    }

    [Test]
    public async Task PlaceOrder_Staff_IsNotAuthorized()
    {
        var answer = await Shop("lin", Roles.Staff).PlaceOrderAsync(Order("MUG"));

        Codes(answer).Should().Contain("TRAX_AUTHORIZATION");
    }

    [Test]
    public async Task PlaceOrder_Customer_AnswersTheOrder()
    {
        var answer = await Shop("ada", Roles.Customer).PlaceOrderAsync(Order("MUG"));

        answer.Data.NotNull().Output.NotNull().Total.Should().Be(12.00m);
    }

    [Test]
    public async Task PlaceOrder_Declined_AnswersTheReason()
    {
        var answer = await Shop("ada", Roles.Customer)
            .PlaceOrderAsync(Order("MUG", "tok_chargeDeclined"));

        Codes(answer).Should().Contain("TRAX_TRAIN_ERROR");
        answer.Errors[0].Message.Should().Be("The card was declined.");
    }

    // The storefront's documents read no order's owner, so this reads it with a document of its
    // own, as text, which the tests let run.
    [Test]
    public async Task Orders_EachCustomerSeesTheirOwn_StaffSeeAll()
    {
        await Shop("ada", Roles.Customer).PlaceOrderAsync(Order("MUG"));
        await Shop("grace", Roles.Customer).PlaceOrderAsync(Order("MUG"));

        static IEnumerable<string?> Owners(JsonElement response) =>
            response
                .GetProperty("data")
                .GetProperty("discover")
                .GetProperty("orders")
                .GetProperty("nodes")
                .EnumerateArray()
                .Select(o => o.GetProperty("customerId").GetString());

        Owners(await Hub.As("grace", Roles.Customer).Post(Orders)).Should().Equal("TraxJwt:grace");
        Owners(await Hub.As("lin", Roles.Staff).Post(Orders))
            .Should()
            .BeEquivalentTo(["TraxJwt:ada", "TraxJwt:grace"]);
    }

    [Test]
    public async Task RunProgress_OnlyTheStarter_CanFollowTheRun()
    {
        const string progress = """
            query Progress($runId: String!) {
              runProgress(runId: $runId) { state steps { name } problem { code } }
            }
            """;
        var placed = await Shop("ada", Roles.Customer).PlaceOrderAsync(Order("MUG"));
        var runId = new { runId = placed.Data.NotNull().ExternalId };

        var mine = (await Hub.As("ada", Roles.Customer).Post(progress, runId))
            .GetProperty("data")
            .GetProperty("runProgress");
        var hers = (await Hub.As("grace", Roles.Customer).Post(progress, runId))
            .GetProperty("data")
            .GetProperty("runProgress");

        mine.GetProperty("state").GetString().Should().Be("COMPLETED");
        mine.GetProperty("steps")
            .EnumerateArray()
            .Select(s => s.GetProperty("name").GetString())
            .Should()
            .StartWith("IdentifyCustomerJunction");
        hers.GetProperty("problem").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }
}
```

The checkout's tests drive the machine through its client, and read its state and refusals as
types: `CheckoutMachineState.Placing`, `RefusalCode.GuardFailed`.

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/CheckoutTests.cs
using Shopfront.Auth;
using Shopfront.Tests.Generated;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

public class CheckoutTests : ShopHubTests
{
    private ShopClient SignedIn(string user) => Shop(user, Roles.Customer);

    private static async Task<Guid> Start(ShopClient shop) =>
        (await shop.Checkout.StartAsync(requestId: "s").ConfigureAwait(false)).Data?.Id
        ?? throw new InvalidOperationException("The checkout did not start.");

    [Test]
    public async Task Checkout_EveryStep_ReachesPlacing()
    {
        var ada = SignedIn("ada").Checkout;
        var id = await Start(SignedIn("ada"));

        await ada.SetLinesAsync(
            id,
            new LinesInput { Lines = [new CartLineInput { Sku = "MUG", Quantity = 2 }] },
            requestId: "a"
        );
        await ada.SetAddressAsync(id, new AddressInput { Address = "1 Main St" }, requestId: "b");
        await ada.ChoosePaymentAsync(
            id,
            new PaymentInput { PaymentToken = "tok_visa" },
            requestId: "c"
        );
        var placed = await ada.PlaceOrderAsync(id, requestId: "d");

        placed.Data.NotNull().State.Should().Be(CheckoutMachineState.Placing);
    }

    [Test]
    public async Task SetAddress_EmptyCart_IsRefusedWithTheReason()
    {
        var ada = SignedIn("ada");
        var id = await Start(ada);

        var refused = await ada.Checkout.SetAddressAsync(
            id,
            new AddressInput { Address = "1 Main St" },
            requestId: "a"
        );

        var problem = refused.Data.NotNull().Problem.NotNull();
        problem.Code.Should().Be(RefusalCode.GuardFailed);
        problem.Message.Should().Be("Put something in the cart and give an address to send it to.");
    }

    [Test]
    public async Task AnotherCustomer_CannotReachTheCheckout()
    {
        var id = await Start(SignedIn("ada"));

        var hers = await SignedIn("grace")
            .Checkout.SetLinesAsync(id, new LinesInput { Lines = [] }, requestId: "a");

        hers.Data?.State.Should().BeNull("a checkout is its owner's");
    }
}
```

```bash
dotnet test
```

## What we have

A storefront that calls the hub through typed functions generated from its own documents, which
the hub checked and registered when it started. It sends ids, not text, and so do the tests.

The next chapter takes the customer through checkout in the browser, with the client `trax
client` already generated for the checkout machine.

## SDK Reference

> [Generated clients](/docs/statemachine/call-a-machine-from-typescript) | [trax client](/docs/reference/cli) | [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest) | [Fetch only what a component needs](/docs/api/fetch-only-what-a-component-needs) | [Run progress](/docs/sdk-reference/graphql-api/run-progress) | [TraxHubTests](/docs/sdk-reference/testing/graphql-testing)

---

Next: [18. Checkout in the browser](/docs/book/checkout-in-the-browser)
