using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Data;
using ShopfrontPlain.Fulfilment;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.Fulfilment;

[TestFixture]
public class FulfilmentTests
{
    private ServiceProvider? provider;

    [SetUp]
    public async Task BuildTheContainer()
    {
        await TestDatabase.Reset();
        provider = new ServiceCollection()
            .AddLogging()
            .AddShop(TestDatabase.Tests)
            .AddPlaceOrder()
            .AddScoped<IShopCaller>(_ => TestCaller.Customer("ada"))
            .BuildServiceProvider();
    }

    [TearDown]
    public async Task DisposeTheContainer()
    {
        if (provider is not null)
            await provider.DisposeAsync();
    }

    [Test]
    public async Task PlaceOrder_Confirmed_QueuesItsFulfilment()
    {
        var scope = (
            provider ?? throw new InvalidOperationException("Not built.")
        ).CreateAsyncScope();
        PlaceOrderOutput order;
        await using (scope.ConfigureAwait(false))
        {
            (_, order) = await scope
                .ServiceProvider.GetRequiredService<PlaceOrderService>()
                .Place(new([new OrderLine("MUG", 2)], "tok_visa"), CancellationToken.None);
        }

        await using var db = TestDatabase.NewContext();
        var queued = await db.Runs.SingleAsync(r => r.Name == FulfilOrderInput.RunName);
        queued.Input.Should().Contain(order.OrderId.ToString());
    }
}
