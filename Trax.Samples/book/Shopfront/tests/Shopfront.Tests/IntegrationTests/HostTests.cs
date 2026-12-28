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
