using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Trax.Core.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Tests.Integration.Fakes.Trains;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.Scheduler.Trains.JobRunner;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests;

/// <summary>
/// With in-memory workers the submitter runs the train before it returns, so a train that fails
/// makes the submit throw after the run has already recorded its outcome. That is a run that was
/// submitted and failed, not a server that could not start it.
/// </summary>
[TestFixture]
public class OperationsRunInMemoryWorkerTests
{
    private ServiceProvider? _provider;

    [OneTimeSetUp]
    public void RunBeforeAnyTests()
    {
        _provider = new ServiceCollection()
            .AddLogging(x => x.SetMinimumLevel(LogLevel.Warning))
            .AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(TestPostgres.ConnectionString))
                    .AddMediator(typeof(AssemblyMarker).Assembly, typeof(JobRunnerTrain).Assembly)
                    .AddScheduler(scheduler => scheduler.UseInMemoryWorkers())
            )
            .AddScoped<IDataContext>(sp =>
                (IDataContext)sp.GetRequiredService<IDataContextProviderFactory>().Create()
            )
            .BuildServiceProvider();
    }

    [OneTimeTearDown]
    public async Task RunAfterAnyTests()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
    }

    [SetUp]
    public async Task TestSetUp()
    {
        await using var scope = _provider.NotNull().CreateAsyncScope();
        await TestSetup.CleanupDatabase(scope.ServiceProvider.GetRequiredService<IDataContext>());
    }

    [Test]
    public async Task A_failing_train_is_a_successful_submit_with_a_failed_run()
    {
        await using var scope = _provider.NotNull().CreateAsyncScope();
        var operations = scope.ServiceProvider.GetRequiredService<IOperationsService>();

        var result = await operations.RunTrainAsync(
            new RunTrainInput(
                typeof(IFailingSchedulerTestTrain).FullName.NotNull(),
                """{"failureMessage":"the train failed"}"""
            ),
            CancellationToken.None
        );

        result.Success.Should().BeTrue(result.Message);

        await using var check = _provider.NotNull().CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<IDataContext>();
        var run = await db.Metadatas.AsNoTracking().SingleAsync(m => m.Id == result.Id);
        run.TrainState.Should().Be(TrainState.Failed, "the run records the train's failure");
        run.FailureReason.Should().Contain("the train failed");
    }

    [Test]
    public async Task A_sandboxed_train_is_refused_by_the_scheduler_s_worker()
    {
        // A hub that registers the train library still may not run a [TraxSandbox] train itself;
        // the run is recorded as refused instead of running in the hub's process.
        await using var scope = _provider.NotNull().CreateAsyncScope();
        var operations = scope.ServiceProvider.GetRequiredService<IOperationsService>();

        var result = await operations.RunTrainAsync(
            new RunTrainInput(typeof(ISandboxedSchedulerTestTrain).FullName.NotNull(), "{}"),
            CancellationToken.None
        );

        await using var check = _provider.NotNull().CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<IDataContext>();
        var run = await db.Metadatas.AsNoTracking().SingleAsync(m => m.Id == result.Id);
        run.TrainState.Should().Be(TrainState.Failed, "the worker refuses to run it in-process");
        run.FailureReason.Should().Contain("runs only inside a sandbox");
    }
}
