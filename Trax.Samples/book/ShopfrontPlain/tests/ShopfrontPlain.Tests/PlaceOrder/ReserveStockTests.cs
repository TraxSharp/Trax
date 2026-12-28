using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Data;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.PlaceOrder;

[TestFixture]
public class ReserveStockTests
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    private static ReserveStock Step(ShopDbContext db) =>
        new(new Inventory(db), NullLogger<ReserveStock>.Instance);

    private static PricedCart Cart(params PricedLine[] lines) =>
        new([.. lines], lines.Sum(l => l.UnitPrice * l.Quantity));

    [Test]
    public async Task Run_InStock_ReservesEveryLine()
    {
        await using var db = TestDatabase.NewContext();

        await Step(db).Run(Cart(new PricedLine("TEE", 3, 25.00m)), CancellationToken.None);

        (await TestDatabase.StockOf("TEE")).Should().Be(0);
    }

    [Test]
    public async Task Run_OneLineOutOfStock_ThrowsAndReservesNothing()
    {
        await using var db = TestDatabase.NewContext();

        var act = () =>
            Step(db)
                .Run(
                    Cart(new PricedLine("MUG", 1, 12.00m), new PricedLine("CAP", 1, 18.50m)),
                    CancellationToken.None
                );

        await act.Should().ThrowAsync<OrderRefusedException>().WithMessage("CAP is out of stock.");
        (await TestDatabase.StockOf("MUG")).Should().Be(10, "the mug was not reserved either");
    }

    [Test]
    public async Task Run_StockChangedSinceItWasRead_IsRefused()
    {
        await using var first = TestDatabase.NewContext();
        await using var second = TestDatabase.NewContext();
        // Both orders read the three T-shirts before either saves.
        await first.Products.SingleAsync(p => p.Sku == "TEE");
        await second.Products.SingleAsync(p => p.Sku == "TEE");

        await Step(first).Run(Cart(new PricedLine("TEE", 3, 25.00m)), CancellationToken.None);
        var act = () =>
            Step(second).Run(Cart(new PricedLine("TEE", 3, 25.00m)), CancellationToken.None);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        (await TestDatabase.StockOf("TEE")).Should().Be(0, "the T-shirts were sold once");
    }
}
