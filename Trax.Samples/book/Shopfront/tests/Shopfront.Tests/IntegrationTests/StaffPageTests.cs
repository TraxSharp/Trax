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
