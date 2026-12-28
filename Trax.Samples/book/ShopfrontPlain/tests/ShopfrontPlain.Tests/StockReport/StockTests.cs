using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.StockReport;
using ShopfrontPlain.Tests.Staff;

namespace ShopfrontPlain.Tests.StockReport;

[TestFixture]
public class StockTests
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    [Test]
    public async Task CountStock_CountsEveryProduct()
    {
        await using var db = TestDatabase.NewContext();

        var report = await new CountStock(
            db,
            new TestClock(new DateTimeOffset(2026, 12, 1, 2, 0, 0, TimeSpan.Zero)),
            NullLogger<CountStock>.Instance
        ).Run(CancellationToken.None);

        report
            .Lines.Should()
            .Equal(new StockLine("CAP", 0), new StockLine("MUG", 10), new StockLine("TEE", 3));
        report.Units.Should().Be(13);
    }

    [Test]
    public async Task LowStock_ListsProductsAtOrBelowTheThreshold()
    {
        await using var db = TestDatabase.NewContext();

        var low = await new Inventory(db).LowStock(3, CancellationToken.None);

        low.Should().Equal("CAP", "TEE");
    }

    [Test]
    public async Task NotifyLowStock_NamesTheLowProducts()
    {
        var staff = new RecordingNotifier();

        await new NotifyLowStock(staff).Run(["CAP", "TEE"], CancellationToken.None);

        staff.Messages.Should().Equal("Low on CAP, TEE.");
    }

    [Test]
    public async Task NotifyLowStock_NothingLow_SaysNothing()
    {
        var staff = new RecordingNotifier();

        await new NotifyLowStock(staff).Run([], CancellationToken.None);

        staff.Messages.Should().BeEmpty();
    }
}
