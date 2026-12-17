using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Orders;

namespace ShopfrontPlain.Tests.Orders;

[TestFixture]
public class OrderFilterTests
{
    [SetUp]
    public async Task OneOrderEach()
    {
        await TestDatabase.Reset();
        await using var db = TestDatabase.NewContext();
        foreach (var customer in new[] { "ada", "grace" })
            db.Orders.Add(
                new Order
                {
                    Id = Guid.NewGuid(),
                    CustomerId = customer,
                    TransactionId = $"tx_{customer}",
                    Total = 12.00m,
                    PlacedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
                    Items =
                    [
                        new OrderItem
                        {
                            Sku = "MUG",
                            Quantity = 1,
                            UnitPrice = 12.00m,
                        },
                    ],
                }
            );
        await db.SaveChangesAsync();
    }

    private static async Task<List<string>> OwnersSeenBy(IShopCaller caller)
    {
        var db = TestDatabase.NewContext(caller: caller);
        await using (db.ConfigureAwait(false))
        {
            return await db
                .Orders.Select(o => o.CustomerId)
                .OrderBy(c => c)
                .ToListAsync()
                .ConfigureAwait(false);
        }
    }

    [Test]
    public async Task Orders_ACustomer_SeesOnlyTheirOwn() =>
        (await OwnersSeenBy(TestCaller.Customer("ada"))).Should().Equal("ada");

    [Test]
    public async Task Orders_Staff_SeeEveryOrder() =>
        (await OwnersSeenBy(TestCaller.Staff)).Should().Equal("ada", "grace");

    [Test]
    public async Task Orders_Nobody_SeesNothing() =>
        (await OwnersSeenBy(NoShopCaller.Instance)).Should().BeEmpty();

    [Test]
    public async Task Items_ACustomer_SeesOnlyTheirOrdersItems()
    {
        await using var db = TestDatabase.NewContext(caller: TestCaller.Customer("ada"));

        (await db.Set<OrderItem>().CountAsync()).Should().Be(1);
    }
}
