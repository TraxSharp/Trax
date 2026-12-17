using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopfrontPlain.Couriers;
using ShopfrontPlain.Fulfilment;
using ShopfrontPlain.Hosting;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Tests.Fulfilment;

[TestFixture]
public class FulfilOrderRunnerTests
{
    private static readonly DateTime Queued = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private ServiceProvider? provider;

    [SetUp]
    public Task ResetTheDatabase() => TestDatabase.Reset();

    [TearDown]
    public async Task DisposeTheContainer()
    {
        if (provider is not null)
            await provider.DisposeAsync();
    }

    private FulfilOrderRunner Runner(IWarehouse warehouse, ICourier courier)
    {
        provider = new ServiceCollection()
            .AddLogging()
            .AddShop(TestDatabase.Tests)
            .AddFulfilment()
            // Fakes that answer at once, registered after AddFulfilment's, so they win.
            .AddSingleton(warehouse)
            .AddSingleton(courier)
            .BuildServiceProvider();
        return provider.GetRequiredService<FulfilOrderRunner>();
    }

    private static async Task<Run> Queue(Run? failed = null)
    {
        var run =
            failed?.Again(Queued.AddMinutes(1), fromCheckpoint: true)
            ?? Run.Queued(
                FulfilOrderInput.RunName,
                "ada",
                new FulfilOrderInput(OrderIds.Sample, Items: 3),
                Queued
            );
        run.SubjectKey ??= $"order:{OrderIds.Sample}";
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            db.Runs.Add(run);
            await db.SaveChangesAsync().ConfigureAwait(false);
        }
        return run;
    }

    private static async Task<Run> Reload(Guid id)
    {
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await db.Runs.AsNoTracking().SingleAsync(r => r.Id == id).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task RunOnce_JoinsTheBranchesAndPacksUnderTheLabel()
    {
        var runner = Runner(
            new FakeWarehouse { ChoosingTime = TimeSpan.Zero, PackingTime = TimeSpan.Zero },
            new FakeCourier { QuoteTime = TimeSpan.Zero }
        );
        var queued = await Queue();

        (await runner.RunOnceAsync(CancellationToken.None)).Should().BeTrue();

        var run = await Reload(queued.Id);
        run.State.Should().Be(RunState.Completed);
        JsonSerializer
            .Deserialize<FulfilOrderOutput>(run.Output ?? "null", RunJson.Options)
            .Should()
            .Be(new FulfilOrderOutput(OrderIds.Sample, "TRK-3179F9C4"));
        run.Checkpoint.Should().BeNull("a completed run needs no checkpoint");
    }

    [Test]
    public async Task Resume_AfterTheLabel_PacksWithoutBuyingAnother()
    {
        var warehouse = new FlakyWarehouse();
        var courier = new CountingCourier();
        var runner = Runner(warehouse, courier);
        var queued = await Queue();
        await runner.RunOnceAsync(CancellationToken.None);
        var failed = await Reload(queued.Id);
        failed.State.Should().Be(RunState.Failed);
        failed.FailureStep.Should().Be("PackOrder");

        var resumed = await Queue(failed);
        await runner.RunOnceAsync(CancellationToken.None);

        (await Reload(resumed.Id)).State.Should().Be(RunState.Completed);
        courier.LabelsAskedFor.Should().Be(1);
        warehouse.Packed.Should().Be(1);
        await using var db = TestDatabase.NewContext();
        (await db.RunSteps.Where(s => s.RunId == resumed.Id).Select(s => s.Name).ToListAsync())
            .Should()
            .Equal("PackOrder");
    }

    [Test]
    public async Task RunOnce_TheOrderIsBeingFulfilled_TakesNoSecondRunOfIt()
    {
        var runner = Runner(new FlakyWarehouse(), new CountingCourier());
        var first = await Queue();
        await Queue();
        await using (var db = TestDatabase.NewContext())
        {
            await db
                .Runs.Where(r => r.Id == first.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.State, RunState.Running));
        }

        (await runner.RunOnceAsync(CancellationToken.None)).Should().BeFalse();
    }
}
