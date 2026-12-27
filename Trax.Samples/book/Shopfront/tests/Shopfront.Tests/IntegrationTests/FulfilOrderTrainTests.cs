using Microsoft.Extensions.DependencyInjection;
using Shopfront.Couriers;
using Shopfront.Extensions;
using Shopfront.Trains.FulfilOrder;
using Shopfront.Warehouse;
using Trax.Core.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Mediator.Testing;

namespace Shopfront.Tests.IntegrationTests;

[TestFixture]
public class FulfilOrderTrainTests
{
    private TrainTestHost? _host;

    [SetUp]
    public void BuildTheContainer() =>
        _host = TrainTestHost
            .For<IFulfilOrderTrain>(services =>
                services
                    .AddShopfront(TestDatabase.ConnectionString)
                    // Fakes that answer at once, registered after AddShopfront's, so they win.
                    .AddSingleton<IWarehouse>(
                        new FakeWarehouse
                        {
                            ChoosingTime = TimeSpan.Zero,
                            PackingTime = TimeSpan.Zero,
                        }
                    )
                    .AddSingleton<ICourier>(new FakeCourier { QuoteTime = TimeSpan.Zero })
            )
            .Effects(effects => effects.UseInMemory())
            .Build();

    [TearDown]
    public async ValueTask DisposeTheContainer()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task RunAsync_JoinsTheBranchesAndPacksUnderTheLabel()
    {
        // 3179f9c4-07ba-4f64-ac64-e7026995cc89
        var orderId = new Guid(
            0x3179f9c4,
            0x07ba,
            0x4f64,
            0xac,
            0x64,
            0xe7,
            0x02,
            0x69,
            0x95,
            0xcc,
            0x89
        );
        var bus = _host.NotNull().Bus;

        var parcel = await bus.RunAsync<FulfilOrderOutput>(
            new FulfilOrderInput { OrderId = orderId, Items = 3 }
        );

        parcel.Should().Be(new FulfilOrderOutput(orderId, "TRK-3179F9C4"));
    }
}
