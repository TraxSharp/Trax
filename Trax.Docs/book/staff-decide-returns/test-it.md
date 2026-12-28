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

Two things the scenarios cannot say are tested against the hub directly, with the tests' generated
client and the fixture's socket, both sending the documents the storefront's manifest registers. Bo's page is pushed Ada's new return without reading the view again,
and Grace, another customer, neither reads Ada's return nor accepts it: the hub answers `NOT_FOUND`, as
it would for a return that does not exist.

`tests/Shopfront.Tests/IntegrationTests/StaffPageTests.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/StaffPageTests.cs
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Shopfront.Auth;
using Shopfront.Tests.Generated;
using Trax.Api.GraphQL.Testing;
using Trax.Client;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

// What the staff page and the storefront see of each other's returns, sent as the pages send it:
// by the persisted ids the hub registered. Bo's page is pushed Ada's new return without reading
// again; Grace, another customer, gets nothing of Ada's.
public class StaffPageTests : ShopHubTests
{
    // As deployed: only registered documents run.
    protected override void ConfigureHost(IWebHostBuilder host)
    {
        base.ConfigureHost(host);
        host.UseSetting("PersistedOperations:Require", "true");
    }

    private async Task<Guid> StartReturn(string user) =>
        (
            await Shop(user, Roles.Customer)
                .OrderReturn.StartAsync(requestId: $"s-{Guid.NewGuid():N}")
                .ConfigureAwait(false)
        )
            .Data
            ?.Id
        ?? throw new InvalidOperationException("The return did not start.");

    [Test]
    public async Task TheStaffPage_IsPushedACustomersNewReturn_WithoutReadingAgain()
    {
        var socket = await Subscribe("bo", Roles.Staff);
        (await Next(socket)).Should().BeEmpty();

        var adas = await StartReturn("ada");

        (await Next(socket)).Should().Equal(adas);
    }

    [Test]
    public async Task AnotherCustomer_GetsNothingOfAdasReturn_AndCannotDecideIt()
    {
        var adas = await StartReturn("ada");
        var grace = Shop("grace", Roles.Customer).OrderReturn;

        var got = await grace.GetAsync(adas);
        got.Data.Should().BeNull();

        var accepted = await grace.AcceptAsync(adas, requestId: "a");
        accepted.Data.NotNull().Problem.NotNull().Code.Should().Be(RefusalCode.NotFound);
    }

    // Opens the hub's socket as the storefront does, with the token in the connection's payload,
    // and subscribes to the returns view's push.
    private async Task<TraxHubSocket> Subscribe(string user, string role)
    {
        var socket = await Hub.ConnectAsync(user, role).ConfigureAwait(false);
        await socket
            .SubscribePersistedAsync("returns", ShopDocuments.ReturnsViewChanged.Id.NotNull())
            .ConfigureAwait(false);
        return socket;
    }

    // The ids of the returns in the next push of the view.
    private static async Task<List<Guid>> Next(TraxHubSocket socket)
    {
        var data = await socket.NextDataAsync("returns").ConfigureAwait(false);
        var view = data.GetProperty("returnsViewChanged")
            .Deserialize<ReturnsViewResult>(TraxJson.Options);
        return [.. view.NotNull().OrderReturn.Select(r => r.Id)];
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

> [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings) | [Views](/docs/sdk-reference/graphql-api/views) | [GraphQL testing](/docs/sdk-reference/testing/graphql-testing)

---

Next: [22. A support agent](/docs/book/a-support-agent)
