using Microsoft.Extensions.DependencyInjection;
using Shopfront.Auth;
using Shopfront.Extensions;
using Shopfront.Trains.FulfilOrder;
using Shopfront.Trains.PlaceOrder;
using Shopfront.Trains.PlaceOrder.Models;
using Trax.Api.GraphQL.Testing;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Mediator.Testing;

namespace Shopfront.Tests.IntegrationTests;

[TestFixture]
public class FulfilmentTests
{
    private TrainTestHost? _host;

    [SetUp]
    public async Task BuildTheContainer()
    {
        await TestDatabase.Reset();
        _host = TrainTestHost
            .For<IPlaceOrderTrain>(services => services.AddShopfront(TestDatabase.ConnectionString))
            .As("ada", Roles.Customer)
            .Build();
    }

    [TearDown]
    public async ValueTask DisposeTheContainer()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task PlaceOrder_Confirmed_QueuesItsFulfilment()
    {
        var bus = _host.NotNull().Bus;

        var order = await bus.RunAsync<PlaceOrderOutput>(
            new PlaceOrderInput { Lines = [new OrderLine("MUG", 2)], PaymentToken = "tok_visa" }
        );

        var scope = _host.NotNull().Services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var queued = data.WorkQueues.Single();
        queued.TrainName.Should().Be(typeof(IFulfilOrderTrain).FullName);
        queued.Input.Should().Contain(order.OrderId.ToString());
    }
}
