using ShopfrontPlain.Fraud;
using ShopfrontPlain.Orders;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.PlaceOrder;

[TestFixture]
public class AssessRiskTests
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    private static readonly PricedCart Cart = new([new PricedLine("MUG", 1, 12.00m)], 12.00m);

    [Test]
    public async Task Run_NoEarlierOrder_IsAFirstOrder()
    {
        await using var db = TestDatabase.NewContext();

        var risk = await new AssessRisk(db).Run("ada", Cart, CancellationToken.None);

        risk.Should().Be(new OrderRisk("ada", 12.00m, FirstOrder: true));
    }

    [Test]
    public async Task Run_AnEarlierOrder_IsNotAFirstOrder()
    {
        await using (var seed = TestDatabase.NewContext())
        {
            seed.Orders.Add(
                new Order
                {
                    CustomerId = "ada",
                    TransactionId = "tx_earlier",
                    Total = 12.00m,
                    PlacedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
                }
            );
            await seed.SaveChangesAsync();
        }
        // Read as ada herself, through the filter, as a run of her order does.
        await using var db = TestDatabase.NewContext(caller: TestCaller.Customer("ada"));

        var risk = await new AssessRisk(db).Run("ada", Cart, CancellationToken.None);

        risk.FirstOrder.Should().BeFalse();
    }
}
