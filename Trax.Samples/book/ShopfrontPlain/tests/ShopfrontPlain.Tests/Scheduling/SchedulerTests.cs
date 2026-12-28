using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Restock;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Scheduling;
using ShopfrontPlain.Staff;
using ShopfrontPlain.Suppliers;
using ShopfrontPlain.Tests.Staff;

namespace ShopfrontPlain.Tests.Scheduling;

// The hub's scheduler and the worker's runner side by side, on a clock the test moves.
[TestFixture]
public class SchedulerTests
{
    private const string FeedDown = "Restock failed: The supplier's feed did not answer.";

    private static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private readonly TestClock clock = new(Start);
    private readonly RecordingNotifier staff = new();
    private ServiceProvider? provider;

    private ServiceProvider Provider =>
        provider ?? throw new InvalidOperationException("Not built.");

    [SetUp]
    public async Task BuildTheContainer()
    {
        await TestDatabase.Reset();
        clock.Now = Start;
        staff.Messages.Clear();
        var schedules = ShopSchedules.All(development: false);
        provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton(
                new RunTimings(
                    RetryDelay: TimeSpan.FromSeconds(5),
                    MaxRetryDelay: TimeSpan.FromSeconds(30),
                    JobTimeout: TimeSpan.FromSeconds(30),
                    StaleTimeout: TimeSpan.FromMinutes(1)
                )
            )
            .AddShop(TestDatabase.Tests)
            .AddScheduledWork()
            .AddScheduler(schedules)
            .AddSingleton<IStaffNotifier>(staff)
            .BuildServiceProvider();
        await using var db = TestDatabase.NewContext();
        await ScheduleRunner.Sync(
            db,
            schedules,
            clock.GetUtcNow().UtcDateTime,
            CancellationToken.None
        );
        Provider.GetRequiredService<FakeSupplier>().IsDown = true;
    }

    [TearDown]
    public async Task DisposeTheContainer()
    {
        if (provider is not null)
            await provider.DisposeAsync();
    }

    // A pass of the hub's scheduler, then whatever the worker can claim.
    private async Task Pass()
    {
        await Provider
            .GetRequiredService<ScheduleRunner>()
            .RunOnceAsync(CancellationToken.None)
            .ConfigureAwait(false);
        var worker = Provider.GetRequiredService<ScheduledWorkRunner>();
        while (await worker.RunOnceAsync(CancellationToken.None).ConfigureAwait(false)) { }
    }

    private static async Task<List<Run>> Restocks()
    {
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await db
                .Runs.AsNoTracking()
                .Where(r => r.Name == RestockInput.RunName)
                .OrderBy(r => r.CreatedAt)
                .ToListAsync()
                .ConfigureAwait(false);
        }
    }

    // Fails the restock until it is set aside: the first run, a retry five seconds after it and
    // one ten seconds after that.
    private async Task FailUntilDeadLettered()
    {
        await Pass().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(4));
        await Pass().ConfigureAwait(false);
        (await Restocks().ConfigureAwait(false))
            .Should()
            .ContainSingle("the first retry waits five seconds");
        clock.Advance(TimeSpan.FromSeconds(1));
        await Pass().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(10));
        await Pass().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromHours(1));
        await Pass().ConfigureAwait(false);
    }

    [Test]
    public async Task Restock_SupplierDown_RetriesWithBackoffThenIsADeadLetter()
    {
        await FailUntilDeadLettered();
        clock.Advance(TimeSpan.FromHours(1));
        await Pass();

        (await Restocks())
            .Select(r => r.State)
            .Should()
            .Equal(Enumerable.Repeat(RunState.Failed, 3));
        await using var db = TestDatabase.NewContext();
        var deadLetter = await db.DeadLetters.SingleAsync();
        deadLetter.Status.Should().Be(DeadLetterStatus.AwaitingIntervention);
        deadLetter.Reason.Should().Be("Max retries exceeded: (3) failures > (2) max retries");
        staff
            .Messages.Should()
            .Equal(
                FeedDown,
                FeedDown,
                FeedDown,
                "restock stopped: Max retries exceeded: (3) failures > (2) max retries."
            );
    }

    [Test]
    public async Task Restock_DeadLetterAcknowledged_RunsAgainOnItsSchedule()
    {
        await FailUntilDeadLettered();
        Provider.GetRequiredService<FakeSupplier>().IsDown = false;
        await using (var db = TestDatabase.NewContext())
        {
            var deadLetter = await db.DeadLetters.SingleAsync();
            deadLetter.Status = DeadLetterStatus.Acknowledged;
            deadLetter.ResolvedAt = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
        }

        clock.Advance(TimeSpan.FromHours(1));
        await Pass();

        (await Restocks())[^1].State.Should().Be(RunState.Completed);
        (await TestDatabase.StockOf("CAP")).Should().Be(5);
    }
}
