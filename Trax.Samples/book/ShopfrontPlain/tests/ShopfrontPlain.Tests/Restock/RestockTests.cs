using Microsoft.Extensions.Logging.Abstractions;
using ShopfrontPlain.Data;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Restock;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Staff;
using ShopfrontPlain.Suppliers;
using ShopfrontPlain.Tests.Staff;

namespace ShopfrontPlain.Tests.Restock;

[TestFixture]
public class RestockTests
{
    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    private static ReceiveDelivery Receive(FakeSupplier supplier, ShopDbContext db) =>
        new(supplier, db, NullLogger<ReceiveDelivery>.Instance);

    private static Run RunOf(string name) =>
        Run.Queued(
            name,
            customerId: null,
            new { },
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)
        );

    [Test]
    public async Task ReceiveDelivery_SupplierUp_AddsACartonToEachShortProduct()
    {
        await using var db = TestDatabase.NewContext();

        var output = await Receive(new FakeSupplier(), db)
            .Run(["CAP", "TEE"], CancellationToken.None);

        output.Delivered.Should().Equal(new Delivery("CAP", 5), new Delivery("TEE", 5));
        (await TestDatabase.StockOf("CAP")).Should().Be(5);
        (await TestDatabase.StockOf("TEE")).Should().Be(8);
    }

    [Test]
    public async Task ReceiveDelivery_SupplierDown_ThrowsAndChangesNothing()
    {
        await using var db = TestDatabase.NewContext();

        var act = () =>
            Receive(new FakeSupplier { IsDown = true }, db).Run(["CAP"], CancellationToken.None);

        await act.Should().ThrowAsync<SupplierUnavailableException>();
        (await TestDatabase.StockOf("CAP")).Should().Be(0);
    }

    [Test]
    public async Task StaffFailureHook_ScheduledRun_TellsStaff()
    {
        var staff = new RecordingNotifier();

        await new StaffFailureHook(staff).OnFailed(
            RunOf(RestockInput.RunName),
            new SupplierUnavailableException("The supplier's feed did not answer."),
            CancellationToken.None
        );

        staff.Messages.Should().Equal("Restock failed: The supplier's feed did not answer.");
    }

    [Test]
    public async Task StaffFailureHook_RunOnARequest_SaysNothing()
    {
        var staff = new RecordingNotifier();

        await new StaffFailureHook(staff).OnFailed(
            RunOf(PlaceOrderService.Name),
            new InvalidOperationException(),
            CancellationToken.None
        );

        staff.Messages.Should().BeEmpty();
    }
}
