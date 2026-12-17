using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Couriers;
using ShopfrontPlain.Fulfilment;
using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Tests.Fulfilment;

[TestFixture]
public class BuyLabelTests
{
    private static readonly FulfilOrderInput Order = new(OrderIds.Sample, Items: 2);

    [Test]
    public async Task Run_PricesTheLabelByTheBoxsWeight()
    {
        var buyLabel = new BuyLabel(new FakeCourier(), NullLogger<BuyLabel>.Instance);

        var label = await buyLabel.Run(
            Order,
            new Box("Small", 1m),
            new CourierRates(4.00m, 1.50m),
            CancellationToken.None
        );

        label.Price.Should().Be(5.50m);
        label.TrackingNumber.Should().Be("TRK-3179F9C4");
    }

    [Test]
    public async Task Run_Twice_BuysOneLabel()
    {
        var buyLabel = new BuyLabel(new FakeCourier(), NullLogger<BuyLabel>.Instance);
        var rates = new CourierRates(4.00m, 1.50m);

        var first = await buyLabel.Run(Order, new Box("Small", 1m), rates, CancellationToken.None);
        var again = await buyLabel.Run(Order, new Box("Large", 3m), rates, CancellationToken.None);

        again
            .TrackingNumber.Should()
            .Be(first.TrackingNumber, "the courier keys a label by its order");
    }
}
