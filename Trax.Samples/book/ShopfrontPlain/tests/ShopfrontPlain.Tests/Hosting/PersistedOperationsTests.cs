using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Http;

namespace ShopfrontPlain.Tests.Hosting;

[TestFixture]
public class PersistedOperationsTests
{
    private WebApplicationFactory<Program>? app;

    [SetUp]
    public async Task StartTheApplication()
    {
        await TestDatabase.Reset();
        app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.Tests)
                // As deployed: only registered requests run.
                .UseSetting("PersistedOperations:Require", "true")
        );
    }

    [TearDown]
    public async Task StopTheApplication()
    {
        if (app is not null)
            await app.DisposeAsync();
    }

    private HttpClient Ada()
    {
        var client = (app ?? throw new InvalidOperationException("Not started.")).CreateClient();
        client.DefaultRequestHeaders.Authorization = new(
            "Bearer",
            DevJwt.Mint("ada", Roles.Customer, TimeProvider.System)
        );
        return client;
    }

    [Test]
    public async Task ARegisteredRequest_Runs()
    {
        using var ada = Ada();

        var response = await ada.PostAsync("/api/checkouts", content: null);

        (await response.Content.ReadFromJsonAsync<CheckoutDto>())?.State.Should().Be("Cart");
    }

    [Test]
    public async Task ARequestTheListDoesNotName_IsRefused()
    {
        using var ada = Ada();

        var response = await ada.GetAsync("/api/checkouts");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<Problem>())
            ?.Code.Should()
            .Be("PERSISTED_OPERATION_REQUIRED");
    }
}
