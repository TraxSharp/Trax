using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Http;
using ShopfrontPlain.Parcels;
using ShopfrontPlain.Payments;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.Checkouts;

[TestFixture]
public class CheckoutTests
{
    private WebApplicationFactory<Program>? app;
    private ServiceProvider? worker;

    [SetUp]
    public async Task StartTheApplication()
    {
        await TestDatabase.Reset();
        app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.Tests)
        );
        worker = new ServiceCollection()
            .AddLogging()
            .AddShop(TestDatabase.Tests)
            .AddPlaceOrder()
            .AddCheckoutRuns()
            .BuildServiceProvider();
    }

    [TearDown]
    public async Task StopTheApplication()
    {
        if (app is not null)
            await app.DisposeAsync();
        if (worker is not null)
            await worker.DisposeAsync();
    }

    private HttpClient SignedIn(string user)
    {
        var client = (app ?? throw new InvalidOperationException("Not started.")).CreateClient();
        client.DefaultRequestHeaders.Authorization = new(
            "Bearer",
            DevJwt.Mint(user, Roles.Customer, TimeProvider.System)
        );
        return client;
    }

    private static async Task<HttpResponseMessage> Send(
        HttpClient client,
        Guid id,
        string trigger,
        CheckoutInput? input = null
    ) =>
        await client
            .PostAsJsonAsync($"/api/checkouts/{id}/{trigger}", input ?? new CheckoutInput())
            .ConfigureAwait(false);

    private static async Task<Guid> Start(HttpClient client)
    {
        var response = await client
            .PostAsync("/api/checkouts", content: null)
            .ConfigureAwait(false);
        return (await Read<CheckoutDto>(response).ConfigureAwait(false)).Id;
    }

    private static async Task<CheckoutDto> Get(HttpClient client, Guid id) =>
        await Read<CheckoutDto>(await client.GetAsync($"/api/checkouts/{id}").ConfigureAwait(false))
            .ConfigureAwait(false);

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(false)
            ?? throw new InvalidOperationException("The hub answered nothing.");
    }

    // Takes a new checkout of two mugs to Payment, paying with this token.
    private static async Task<Guid> ToPayment(HttpClient client, string paymentToken)
    {
        var id = await Start(client).ConfigureAwait(false);
        await Send(client, id, "SetLines", new([new OrderLine("MUG", 2)])).ConfigureAwait(false);
        await Send(client, id, "SetAddress", new(Address: "1 Main St")).ConfigureAwait(false);
        await Send(client, id, "ChoosePayment", new(PaymentToken: paymentToken))
            .ConfigureAwait(false);
        return id;
    }

    // Runs the order a checkout queued, as the worker process would.
    private async Task RunTheQueuedOrder() =>
        (
            await (worker ?? throw new InvalidOperationException("Not started."))
                .GetRequiredService<PlaceOrderRunner>()
                .RunOnceAsync(CancellationToken.None)
                .ConfigureAwait(false)
        )
            .Should()
            .BeTrue();

    [Test]
    public async Task Checkout_EveryStep_ReachesPlacing()
    {
        var ada = SignedIn("ada");
        var id = await ToPayment(ada, "tok_visa");

        var placed = await Read<CheckoutDto>(await Send(ada, id, "PlaceOrder"));

        placed.State.Should().Be("Placing");
    }

    [Test]
    public async Task SetAddress_EmptyCart_IsRefusedWithTheReason()
    {
        var ada = SignedIn("ada");
        var id = await Start(ada);

        var refused = await Send(ada, id, "SetAddress", new(Address: "1 Main St"));

        var problem = await refused.Content.ReadFromJsonAsync<Problem>();
        problem.Should().NotBeNull();
        problem?.Code.Should().Be("GUARD_FAILED");
        problem
            ?.Message.Should()
            .Be("Put something in the cart and give an address to send it to.");
    }

    [Test]
    public async Task AnotherCustomer_CannotReachTheCheckout()
    {
        var id = await Start(SignedIn("ada"));

        var hers = await Send(SignedIn("grace"), id, "SetLines", new(Lines: []));

        hers.StatusCode.Should().Be(HttpStatusCode.NotFound, "a checkout is its owner's");
    }

    [Test]
    public async Task Placing_TheOrderGoesThrough_IsPlacedWithTheOrder()
    {
        var ada = SignedIn("ada");
        var id = await ToPayment(ada, "tok_visa");
        await Send(ada, id, "PlaceOrder");

        await RunTheQueuedOrder();

        var placed = await Get(ada, id);
        placed.State.Should().Be("Placed");
        placed.Context.OrderId.Should().NotBeNull();
        (await TestDatabase.StockOf("MUG")).Should().Be(8);
    }

    [Test]
    public async Task Placing_Declined_FailsAndRetryPlacesItAgain()
    {
        var ada = SignedIn("ada");
        var id = await ToPayment(ada, FakePaymentProvider.DeclinedToken);
        await Send(ada, id, "PlaceOrder");

        await RunTheQueuedOrder();
        (await Get(ada, id)).State.Should().Be("Failed");

        var retried = await Read<CheckoutDto>(await Send(ada, id, "Retry"));
        retried.State.Should().Be("Placing");
        await RunTheQueuedOrder();
        (await Get(ada, id)).State.Should().Be("Failed");
        (await TestDatabase.StockOf("MUG")).Should().Be(10, "nothing was sold");
    }

    [Test]
    public async Task Track_TheParcelIsDelivered_TheCheckoutIsDelivered()
    {
        var ada = SignedIn("ada");
        var id = await ToPayment(ada, "tok_visa");
        await Send(ada, id, "PlaceOrder");
        await RunTheQueuedOrder();

        var shipping = await Read<CheckoutDto>(await Send(ada, id, "Track"));
        shipping.State.Should().Be("Shipping");
        shipping.Context.ParcelId.Should().NotBeNull();

        // The parcel's timers, a minute packed and a minute in transit, on a clock moved by hand.
        var clock = new TestClock(TimeProvider.System.GetUtcNow());
        await using var timers = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(clock)
            .AddShop(TestDatabase.Tests)
            .AddPlaceOrder()
            .AddCheckoutRuns()
            .BuildServiceProvider();
        var parcels = timers.GetRequiredService<ParcelTimers>();
        clock.Advance(TimeSpan.FromSeconds(61));
        await parcels.RunOnceAsync(CancellationToken.None);
        (await Get(ada, id)).State.Should().Be("Shipping", "the parcel is only in transit");
        clock.Advance(TimeSpan.FromSeconds(61));
        await parcels.RunOnceAsync(CancellationToken.None);

        (await Get(ada, id)).State.Should().Be("Delivered");
    }
}
