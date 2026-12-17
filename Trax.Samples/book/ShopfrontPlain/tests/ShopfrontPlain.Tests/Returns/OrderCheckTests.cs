using ShopfrontPlain.Orders;
using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

[TestFixture]
public class OrderCheckTests
{
    private static readonly Guid AdasOrder = Guid.NewGuid();

    [SetUp]
    public async Task PlaceAdasOrder()
    {
        await TestDatabase.Reset();
        await using var db = TestDatabase.NewContext();
        db.Orders.Add(
            new Order
            {
                Id = AdasOrder,
                CustomerId = "ada",
                Total = 24.00m,
                TransactionId = "tx_test",
                PlacedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            }
        );
        await db.SaveChangesAsync();
    }

    private static async Task<bool> Check(string orderId, string customerId)
    {
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await new OrderCheck(db)
                .IsTheirOrderAsync(orderId, customerId, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    [Test]
    public async Task HerOwnOrder_IsAccepted() =>
        (await Check(AdasOrder.ToString(), "ada")).Should().BeTrue();

    [Test]
    public async Task SomeoneElsesOrder_IsRefused() =>
        (await Check(AdasOrder.ToString(), "bo")).Should().BeFalse();

    [Test]
    public async Task NotAnOrderId_IsRefused() =>
        (await Check("not-an-order", "ada")).Should().BeFalse();
}
