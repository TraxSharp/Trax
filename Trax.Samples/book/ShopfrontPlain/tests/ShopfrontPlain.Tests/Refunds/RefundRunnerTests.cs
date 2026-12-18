using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Mail;
using ShopfrontPlain.Orders;
using ShopfrontPlain.Payments;
using ShopfrontPlain.Refunds;
using ShopfrontPlain.Returns;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Staff;
using ShopfrontPlain.Tests.Staff;

namespace ShopfrontPlain.Tests.Refunds;

[TestFixture]
public class RefundRunnerTests
{
    private const string AdasOrder = "5d0c4b1e-8f8a-4c39-9a51-3e1f0b6f2a10";
    private const string AdasReturn = "0e7a4c2d-3b1f-4d8e-a6c9-5f2b1e0d7c34";
    private static readonly DateTime Accepted = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    // NUnit shares one instance of the fixture between its tests, so each test makes its own.
    private TestClock clock = new(new DateTimeOffset(Accepted));
    private RecordingNotifier staff = new();
    private CountingReader reader = new();
    private ServiceProvider? provider;

    [SetUp]
    public Task ResetTheDatabase()
    {
        clock = new TestClock(new DateTimeOffset(Accepted));
        staff = new RecordingNotifier();
        reader = new CountingReader();
        return TestDatabase.Reset();
    }

    [TearDown]
    public async Task DisposeTheContainer()
    {
        if (provider is not null)
            await provider.DisposeAsync();
    }

    private RefundRunner Runner()
    {
        provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(clock)
            .AddShop(TestDatabase.Tests)
            .AddRefunds()
            .AddSingleton<IStaffNotifier>(staff)
            .AddSingleton<IReturnReader>(reader)
            .BuildServiceProvider();
        return provider.GetRequiredService<RefundRunner>();
    }

    private ServiceProvider Services =>
        provider ?? throw new InvalidOperationException("Runner() builds the container.");

    private FakePaymentProvider Payments => Services.GetRequiredService<FakePaymentProvider>();

    private FakeCustomerMailer Mail => Services.GetRequiredService<FakeCustomerMailer>();

    private static async Task Queue(string reason, decimal paid)
    {
        var ret = new OrderReturn
        {
            Id = Guid.Parse(AdasReturn, CultureInfo.InvariantCulture),
            CustomerId = "ada",
            State = ReturnState.Accepted,
            OrderId = AdasOrder,
            Reason = reason,
            CreatedAt = Accepted,
            UpdatedAt = Accepted,
        };
        var order = new Order
        {
            Id = Guid.Parse(AdasOrder, CultureInfo.InvariantCulture),
            CustomerId = "ada",
            Total = paid,
            TransactionId = "tx_test",
        };
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            db.OrderReturns.Add(ret);
            QueueRefund.Add(db, ret, order, Accepted);
            await db.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    private static async Task<Refund> Reload()
    {
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await db.Refunds.AsNoTracking().SingleAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task RunOnce_ItArrivedBroken_RefundsEverything()
    {
        var runner = Runner();
        await Queue("It arrived broken", paid: 24.00m);

        (await runner.RunOnceAsync(CancellationToken.None)).Should().BeTrue();

        var refund = await Reload();
        refund.State.Should().Be(RefundState.Done);
        refund.Refunded.Should().BeTrue();
        refund.Amount.Should().Be(24.00m);
        Payments.Refunds.Should().Be(1);
    }

    [Test]
    public async Task RunOnce_SheChangedHerMind_KeepsTheReturnPostage()
    {
        var runner = Runner();
        await Queue("I changed my mind", paid: 24.00m);

        await runner.RunOnceAsync(CancellationToken.None);

        var refund = await Reload();
        refund.Refunded.Should().BeTrue();
        refund.Amount.Should().Be(19.05m);
    }

    [Test]
    public async Task RunOnce_ALargeRefund_WaitsForStaff()
    {
        var runner = Runner();
        await Queue("It arrived broken", paid: 240.00m);

        await runner.RunOnceAsync(CancellationToken.None);

        (await Reload()).Refunded.Should().BeFalse();
        Payments.Refunds.Should().Be(0);
        staff.Messages.Should().ContainSingle().Which.Should().Contain("waits for a person");
    }

    // The refund times out, then the email fails. The second try reuses the answers, and the third
    // only sends the email: the reader is asked once and the money goes back once.
    [Test]
    public async Task RunOnce_FailsTwice_AsksOnceAndRefundsOnce()
    {
        var runner = Runner();
        await Queue("It arrived broken", paid: 24.00m);
        Payments.NextRefundTimesOut = true;
        Mail.NextSendFails = true;

        await runner.RunOnceAsync(CancellationToken.None);
        (await Reload()).Failures.Should().Be(1);
        (await runner.RunOnceAsync(CancellationToken.None))
            .Should()
            .BeFalse("the retry waits out its backoff");

        clock.Advance(RunTimings.Default.RetryDelayAfter(1));
        await runner.RunOnceAsync(CancellationToken.None);
        clock.Advance(RunTimings.Default.RetryDelayAfter(2));
        await runner.RunOnceAsync(CancellationToken.None);

        var refund = await Reload();
        refund.State.Should().Be(RefundState.Done);
        refund.Failures.Should().Be(2);
        reader.Asked.Should().Be(1);
        Payments.Refunds.Should().Be(1);

        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            var runs = await db
                .Runs.Where(r => r.Name == RefundRunner.RunName)
                .OrderBy(r => r.CreatedAt)
                .ToListAsync();
            runs.Select(r => r.State)
                .Should()
                .Equal(RunState.Failed, RunState.Failed, RunState.Completed);
            runs.Select(r => r.FailureStep).Should().Equal("IssueRefund", "EmailCustomer", null);
            var last = runs[^1].Id;
            (await db.RunSteps.Where(s => s.RunId == last).Select(s => s.Name).ToListAsync())
                .Should()
                .Equal("EmailCustomer");
        }
    }

    [Test]
    public async Task RunOnce_FailsEveryTime_GivesUpAfterTwoRetries()
    {
        var runner = Runner();
        await Queue("It arrived broken", paid: 24.00m);

        for (var failure = 1; failure <= RefundRunner.MaxRetries + 1; failure++)
        {
            Payments.NextRefundTimesOut = true;
            await runner.RunOnceAsync(CancellationToken.None);
            clock.Advance(RunTimings.Default.MaxRetryDelay);
        }

        var refund = await Reload();
        refund.State.Should().Be(RefundState.Failed);
        refund.NextTryAt.Should().BeNull();
        (await runner.RunOnceAsync(CancellationToken.None)).Should().BeFalse();
        Payments.Refunds.Should().Be(0);
    }
}
