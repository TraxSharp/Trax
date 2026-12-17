using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Data;
using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Tests.PlaceOrder;

[TestFixture]
public class PriceCartTests
{
    private ShopDbContext? db;

    [SetUp]
    public async Task ResetTheDatabase()
    {
        await TestDatabase.Reset();
        db = TestDatabase.NewContext();
    }

    [TearDown]
    public async Task DisposeTheContext()
    {
        if (db is not null)
            await db.DisposeAsync();
    }

    private PriceCart Step() =>
        new(
            new Inventory(db ?? throw new InvalidOperationException("No context.")),
            NullLogger<PriceCart>.Instance
        );

    private static PlaceOrderInput Order(params OrderLine[] lines) => new([.. lines], "tok_visa");

    [Test]
    public async Task Run_TwoLines_PricesEachAndTotalsThem()
    {
        var cart = await Step()
            .Run(Order(new OrderLine("MUG", 2), new OrderLine("TEE", 1)), CancellationToken.None);

        cart.Lines.Select(l => l.UnitPrice).Should().Equal(12.00m, 25.00m);
        cart.Total.Should().Be(49.00m);
    }

    [Test]
    public async Task Run_EmptyCart_Throws()
    {
        var act = () => Step().Run(Order(), CancellationToken.None);

        await act.Should().ThrowAsync<OrderRefusedException>().WithMessage("The cart is empty.");
    }

    [Test]
    public async Task Run_UnknownSku_Throws()
    {
        var act = () => Step().Run(Order(new OrderLine("HAT", 1)), CancellationToken.None);

        await act.Should()
            .ThrowAsync<OrderRefusedException>()
            .WithMessage("HAT is not in the catalogue.");
    }

    [Test]
    public async Task Run_ZeroQuantity_Throws()
    {
        var act = () => Step().Run(Order(new OrderLine("MUG", 0)), CancellationToken.None);

        await act.Should()
            .ThrowAsync<OrderRefusedException>()
            .WithMessage("MUG: the quantity must be at least 1.");
    }
}
