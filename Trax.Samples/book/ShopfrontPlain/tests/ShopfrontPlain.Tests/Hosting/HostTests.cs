using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Http;
using ShopfrontPlain.Orders;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Runs;

namespace ShopfrontPlain.Tests.Hosting;

[TestFixture]
public class HostTests
{
    private WebApplicationFactory<Program>? app;

    [SetUp]
    public async Task StartTheApplication()
    {
        await TestDatabase.Reset();
        app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.Tests)
        );
    }

    [TearDown]
    public async Task StopTheApplication()
    {
        if (app is not null)
            await app.DisposeAsync();
    }

    private HttpClient Anonymous() =>
        (app ?? throw new InvalidOperationException("Not started.")).CreateClient();

    private HttpClient SignedIn(string user, string role)
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Authorization = new(
            "Bearer",
            DevJwt.Mint(user, role, TimeProvider.System)
        );
        return client;
    }

    private static Task<HttpResponseMessage> Place(
        HttpClient client,
        string sku,
        string paymentToken = "tok_visa"
    ) =>
        client.PostAsJsonAsync(
            "/api/orders",
            new PlaceOrderInput([new OrderLine(sku, 1)], paymentToken)
        );

    private static async Task<T> Read<T>(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(false)
        ?? throw new InvalidOperationException("The hub answered nothing.");

    [Test]
    public async Task Products_Anonymous_ListsTheCatalogue()
    {
        var products = await Anonymous().GetFromJsonAsync<List<ProductRow>>("/api/products");

        (products ?? []).Select(p => p.Sku).Should().Equal("CAP", "MUG", "TEE");
    }

    [Test]
    public async Task PlaceOrder_Anonymous_IsNotAuthorized()
    {
        var response = await Place(Anonymous(), "MUG");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task PlaceOrder_Staff_IsNotAuthorized()
    {
        var response = await Place(SignedIn("lin", Roles.Staff), "MUG");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Read<Problem>(response)).Code.Should().Be("FORBIDDEN");
    }

    [Test]
    public async Task PlaceOrder_Customer_AnswersTheOrder()
    {
        var placed = await Read<PlacedOrder>(await Place(SignedIn("ada", Roles.Customer), "MUG"));

        placed.Output.Total.Should().Be(12.00m);
    }

    [Test]
    public async Task PlaceOrder_Declined_AnswersTheReason()
    {
        var response = await Place(SignedIn("ada", Roles.Customer), "MUG", "tok_chargeDeclined");

        var problem = await Read<Problem>(response);
        problem.Code.Should().Be("TRAIN_ERROR");
        problem.Message.Should().Be("The card was declined.");
    }

    [Test]
    public async Task Orders_EachCustomerSeesTheirOwn_StaffSeeAll()
    {
        await Place(SignedIn("ada", Roles.Customer), "MUG");
        await Place(SignedIn("grace", Roles.Customer), "MUG");

        static async Task<IEnumerable<string>> Owners(HttpClient client) =>
            (
                await client.GetFromJsonAsync<List<OrderRow>>("/api/orders").ConfigureAwait(false)
                ?? []
            ).Select(o => o.CustomerId);

        (await Owners(SignedIn("grace", Roles.Customer))).Should().Equal("grace");
        (await Owners(SignedIn("lin", Roles.Staff))).Should().BeEquivalentTo(["ada", "grace"]);
    }

    [Test]
    public async Task RunProgress_OnlyTheStarter_CanFollowTheRun()
    {
        var placed = await Read<PlacedOrder>(await Place(SignedIn("ada", Roles.Customer), "MUG"));

        var mine = await Read<RunDto>(
            await SignedIn("ada", Roles.Customer).GetAsync($"/api/runs/{placed.RunId}")
        );
        var hers = await Read<Problem>(
            await SignedIn("grace", Roles.Customer).GetAsync($"/api/runs/{placed.RunId}")
        );

        mine.State.Should().Be("Completed");
        mine.Steps.Select(s => s.Name).Should().StartWith("IdentifyCustomer");
        hers.Code.Should().Be("NOT_FOUND");
    }
}
