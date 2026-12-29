using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Services.ServiceTrain;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainExecution;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.CancellationRegistry;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.LocalWorkerService;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.Scheduler.Trains.JobDispatcher;
using Trax.Scheduler.Trains.JobRunner;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests;

/// <summary>
/// A queued input's dictionary keys are the caller's data. They reach the train as the caller
/// wrote them through the whole queued path: the queue's stored row, the dispatcher's read of it,
/// the Postgres job submitter's copy for the worker, and the local worker's read of that copy.
/// </summary>
[TestFixture]
[NonParallelizable]
public class QueuedInputDictionaryKeysTests
{
    private ServiceProvider? _services;

    [OneTimeSetUp]
    public void BuildHost() =>
        _services = new ServiceCollection()
            .AddLogging(x => x.AddProvider(NullLoggerProvider.Instance))
            .AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(TestPostgres.ConnectionString))
                    .AddMediator(typeof(AssemblyMarker).Assembly, typeof(JobRunnerTrain).Assembly)
                    // No in-memory workers: the dispatcher hands the run to the Postgres job
                    // submitter, and a local worker runs it from trax.background_job.
                    .AddScheduler(scheduler => scheduler)
            )
            .AddScoped<IDataContext>(sp =>
                (IDataContext)sp.GetRequiredService<IDataContextProviderFactory>().Create()
            )
            .BuildServiceProvider();

    [OneTimeTearDown]
    public async Task DisposeHost()
    {
        if (_services is not null)
            await _services.DisposeAsync().ConfigureAwait(false);
    }

    [SetUp]
    public async Task CleanUp()
    {
        TotalsTrain.Seen = null;
        var scope = _services.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        await TestSetup
            .CleanupDatabase(scope.ServiceProvider.GetRequiredService<IDataContext>())
            .ConfigureAwait(false);
    }

    [Test]
    public async Task A_queued_input_reaches_the_train_with_its_dictionary_keys_as_written()
    {
        var scope = _services.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        scope
            .ServiceProvider.GetRequiredService<IJobSubmitter>()
            .Should()
            .BeOfType<PostgresJobSubmitter>("the path under test is the local workers'");

        var queued = await scope
            .ServiceProvider.GetRequiredService<ITrainExecutionService>()
            .QueueAsync(typeof(ITotalsTrain).FullName.NotNull(), """{"totals":{"Ada":1,"bo":2}}""")
            .ConfigureAwait(false);

        await scope
            .ServiceProvider.GetRequiredService<IJobDispatcherTrain>()
            .Run(Unit.Default)
            .ConfigureAwait(false);

        var worker = new LocalWorkerService(
            _services.NotNull(),
            new LocalWorkerOptions
            {
                WorkerCount = 1,
                PollingInterval = TimeSpan.FromMilliseconds(100),
            },
            new CancellationRegistry(),
            NullLogger<LocalWorkerService>.Instance,
            scope.ServiceProvider.GetRequiredService<ISqlDialect>()
        );
        await worker.StartAsync(CancellationToken.None).ConfigureAwait(false);
        var state = await WaitForEnd(scope.ServiceProvider, queued.ExternalId)
            .ConfigureAwait(false);
        await worker.StopAsync(CancellationToken.None).ConfigureAwait(false);

        state.Should().Be(TrainState.Completed);
        TotalsTrain
            .Seen.NotNull()
            .Should()
            .BeEquivalentTo(
                ["Ada", "bo"],
                "a dictionary's keys are the caller's data, not member names to rename"
            );
    }

    private static async Task<TrainState?> WaitForEnd(IServiceProvider services, string externalId)
    {
        var factory = services.GetRequiredService<IDataContextProviderFactory>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var context = await factory
                .CreateDbContextAsync(CancellationToken.None)
                .ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var state = await context
                    .Metadatas.AsNoTracking()
                    .Where(m => m.ExternalId == externalId)
                    .Select(m => (TrainState?)m.TrainState)
                    .FirstOrDefaultAsync(CancellationToken.None)
                    .ConfigureAwait(false);
                if (state is TrainState.Completed or TrainState.Failed)
                    return state;
            }

            try
            {
                // allowed-delay: the pause between polls of the run's end
                await Task.Delay(50, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        return null;
    }

    public record TotalsInput
    {
        public IDictionary<string, int> Totals { get; init; } =
            new Dictionary<string, int>(StringComparer.Ordinal);
    }

    public interface ITotalsTrain : IServiceTrain<TotalsInput, Unit>;

    public class TotalsTrain : ServiceTrain<TotalsInput, Unit>, ITotalsTrain
    {
        public static IReadOnlyList<string>? Seen { get; set; }

        protected override Task<Either<Exception, Unit>> Junctions() =>
            Chain("Note", Note).Resolve();

        private static void Note(TotalsInput input) => Seen = [.. input.Totals.Keys];
    }
}
