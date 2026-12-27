using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Shopfront.Auth;
using Shopfront.Tests.Generated;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

public class PersistedOperationsTests : ShopHubTests
{
    // As deployed: only registered documents run.
    protected override void ConfigureHost(IWebHostBuilder host)
    {
        base.ConfigureHost(host);
        host.UseSetting("PersistedOperations:Require", "true");
    }

    [Test]
    public async Task ARegisteredDocument_SentByItsId_Runs()
    {
        var started = await Shop("ada", Roles.Customer).Checkout.StartAsync(requestId: "s");

        started.Data.NotNull().State.Should().Be(CheckoutMachineState.Cart);
    }

    [Test]
    public async Task TheSameDocument_SentAsText_IsRefused()
    {
        using var ada = Hub.As("ada", Roles.Customer);

        var response = await ada.PostAsJsonAsync(
            "/trax/graphql",
            new { query = ShopDocuments.CheckoutStart.Text, variables = new { requestId = "s" } }
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.ErrorCodes().Should().Equal("PERSISTED_OPERATION_REQUIRED");
    }
}
