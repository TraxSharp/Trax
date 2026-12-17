using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Data;
using ShopfrontPlain.Failures;
using ShopfrontPlain.Fraud;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Payments;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Runs;

namespace ShopfrontPlain.Tests.PlaceOrder;

[TestFixture]
public class PlaceOrderTests
{
    private const string Ada = "ada";

    private ServiceProvider? provider;

    private async Task Build(Action<IServiceCollection>? replace = null)
    {
        await TestDatabase.Reset().ConfigureAwait(false);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddShop(TestDatabase.Tests);
        services.AddPlaceOrder();
        // The caller a signed-in request would have given the run.
        services.AddScoped<IShopCaller>(_ => TestCaller.Customer(Ada));
        replace?.Invoke(services);
        provider = services.BuildServiceProvider();
    }

    [TearDown]
    public async Task DisposeTheContainer()
    {
        if (provider is not null)
            await provider.DisposeAsync();
    }

    // A payment token no other test uses, to find this run's record among any others.
    private static string NewToken() => $"tok_{Guid.NewGuid():N}";

    private static PlaceOrderInput Order(string paymentToken, string sku, int quantity = 1) =>
        new([new OrderLine(sku, quantity)], paymentToken);

    private async Task<PlaceOrderOutput> Place(PlaceOrderInput input)
    {
        var scope = (
            provider ?? throw new InvalidOperationException("Not built.")
        ).CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var (_, output) = await scope
                .ServiceProvider.GetRequiredService<PlaceOrderService>()
                .Place(input, CancellationToken.None)
                .ConfigureAwait(false);
            return output;
        }
    }

    [Test]
    public async Task Place_InStock_StoresTheOrderForTheCaller()
    {
        await Build();
        var token = NewToken();

        var output = await Place(Order(token, "MUG"));

        var run = await RunFor(token);
        run.State.Should().Be(RunState.Completed);
        run.Output.Should().Contain(output.TransactionId);
        await using var db = TestDatabase.NewContext();
        (await db.Orders.SingleAsync()).CustomerId.Should().Be(Ada);
        (await TestDatabase.StockOf("MUG")).Should().Be(9);
        // The receipt link is the customer's, and stays out of the record.
        (await db.RunSteps.SingleAsync(s => s.RunId == run.Id && s.Name == "TakePayment"))
            .Output.Should()
            .Contain(output.TransactionId)
            .And.NotContain("receipts");
    }

    [Test]
    public async Task Place_LargeFirstOrder_IsHeldBeforeStockOrPayment()
    {
        await Build();
        var token = NewToken();

        var act = () => Place(Order(token, "MUG", 9));

        await act.Should()
            .ThrowAsync<OrderRefusedException>()
            .WithMessage("*You have not been charged.");
        (await RunFor(token)).FailureStep.Should().Be("RefuseOrder");
        (await TestDatabase.StockOf("MUG")).Should().Be(10);
    }

    [Test]
    public async Task Place_DeciderSaysYes_HoldsEvenASmallOrder()
    {
        var decider = new ScriptedFraudDecider(0.9);
        await Build(services => services.AddSingleton<IFraudDecider>(decider));

        var act = () => Place(Order(NewToken(), "MUG"));

        await act.Should().ThrowAsync<OrderRefusedException>();
        decider
            .Requests.Should()
            .ContainSingle()
            .Which.Should()
            .Be(new OrderRisk(Ada, 12.00m, FirstOrder: true));
    }

    [Test]
    public async Task Place_OutOfStock_FailsAtReserveStockAsPermanent()
    {
        await Build();
        var token = NewToken();

        var act = () => Place(Order(token, "CAP"));

        await act.Should().ThrowAsync<OrderRefusedException>().WithMessage("CAP is out of stock.");
        var run = await RunFor(token);
        run.State.Should().Be(RunState.Failed);
        run.FailureStep.Should().Be("ReserveStock");
        run.FailureClass.Should().Be(FailureClass.Permanent);
    }

    [Test]
    public async Task Place_Declined_FailsAtTakePaymentAndStoresNoOrder()
    {
        await Build();

        var act = () => Place(Order(FakePaymentProvider.DeclinedToken, "MUG"));

        await act.Should()
            .ThrowAsync<OrderRefusedException>()
            .WithMessage("The card was declined.");
        var run = await RunFor(FakePaymentProvider.DeclinedToken);
        run.FailureStep.Should().Be("TakePayment");
        run.FailureClass.Should().Be(FailureClass.Permanent);
        await using var db = TestDatabase.NewContext();
        (await db.Orders.AnyAsync()).Should().BeFalse();
        (await TestDatabase.StockOf("MUG")).Should().Be(10);
    }

    [Test]
    public async Task Place_FifthCharge_TimesOutAsTransient()
    {
        await Build();
        for (var i = 0; i < 4; i++)
            await Place(Order(NewToken(), "MUG"));
        var token = NewToken();

        var act = () => Place(Order(token, "MUG"));

        await act.Should().ThrowExactlyAsync<TimeoutException>();
        var run = await RunFor(token);
        run.FailureStep.Should().Be("TakePayment");
        run.FailureClass.Should().Be(FailureClass.Transient);
    }

    private static async Task<Run> RunFor(string paymentToken)
    {
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            var runs = await db
                .Runs.Where(r => r.Name == PlaceOrderService.Name)
                .ToListAsync()
                .ConfigureAwait(false);
            return runs.Single(r => r.Input.Contains(paymentToken, StringComparison.Ordinal));
        }
    }
}
