using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Fulfilment;
using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Tests.Fulfilment;

[TestFixture]
public class PackOrderTests
{
    [Test]
    public async Task Run_PacksTheOrderUnderItsLabel()
    {
        var packOrder = new PackOrder(
            new FakeWarehouse { PackingTime = TimeSpan.Zero },
            NullLogger<PackOrder>.Instance
        );

        var parcel = await packOrder.Run(
            new FulfilOrderInput(OrderIds.Sample, Items: 2),
            new ShippingLabel("TRK-1", 5.50m),
            CancellationToken.None
        );

        parcel.Should().Be(new FulfilOrderOutput(OrderIds.Sample, "TRK-1"));
    }
}
