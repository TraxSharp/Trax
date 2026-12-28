using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.LocalWorkerService;
using Trax.Scheduler.Tests.Integration.Fixtures;

namespace Trax.Scheduler.Tests.Integration.UnitTests;

/// <summary>
/// <c>QueueForWorkers()</c> queues jobs in the database and starts no local workers, and
/// <c>FastInDevelopment()</c> shortens the retry and stale-run timings only in Development.
/// </summary>
[TestFixture]
public class QueueForWorkersTests
{
    private static readonly string ConnectionString = TestPostgres.ConnectionStringFor(
        "trax_scheduler_default_submitter"
    );

    [Test]
    public void A_hub_that_queues_for_workers_submits_to_the_database_and_runs_nothing()
    {
        var services = Scheduler(scheduler => scheduler.QueueForWorkers());

        services
            .LastOrDefault(d => d.ServiceType == typeof(IJobSubmitter))
            ?.ImplementationType.Should()
            .Be(typeof(PostgresJobSubmitter));
        services.Should().NotContain(d => d.ImplementationType == typeof(LocalWorkerService));
        services.Should().NotContain(d => d.ServiceType == typeof(LocalWorkerOptions));
    }

    [Test]
    public void Without_it_the_hub_runs_jobs_itself()
    {
        var services = Scheduler(scheduler => scheduler);

        services.Should().Contain(d => d.ImplementationType == typeof(LocalWorkerService));
    }

    [Test]
    public void Queueing_for_workers_without_a_database_is_refused()
    {
        var act = () =>
            new ServiceCollection()
                .AddLogging()
                .AddTrax(trax =>
                    trax.AddEffects(effects => effects.UseInMemory())
                        .AddMediator(typeof(AssemblyMarker).Assembly)
                        .AddScheduler(scheduler => scheduler.QueueForWorkers())
                );

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*QueueForWorkers()*no database provider*");
    }

    [Test]
    public void FastInDevelopment_shortens_the_timings_in_Development()
    {
        var configuration = Configuration(
            Scheduler(scheduler => scheduler.FastInDevelopment(), "Development")
        );

        configuration.DefaultRetryDelay.Should().Be(TimeSpan.FromSeconds(5));
        configuration.MaxRetryDelay.Should().Be(TimeSpan.FromSeconds(30));
        configuration.DefaultJobTimeout.Should().Be(TimeSpan.FromSeconds(30));
        configuration.StaleInProgressTimeout.Should().Be(TimeSpan.FromMinutes(1));
    }

    [TestCase("Production")]
    [TestCase(null)]
    public void FastInDevelopment_changes_nothing_anywhere_else(string? environment)
    {
        var fast = Configuration(
            Scheduler(scheduler => scheduler.FastInDevelopment(), environment)
        );
        var plain = Configuration(Scheduler(scheduler => scheduler, environment));

        fast.DefaultRetryDelay.Should().Be(plain.DefaultRetryDelay);
        fast.MaxRetryDelay.Should().Be(plain.MaxRetryDelay);
        fast.DefaultJobTimeout.Should().Be(plain.DefaultJobTimeout);
        fast.StaleInProgressTimeout.Should().Be(plain.StaleInProgressTimeout);
    }

    [Test]
    public void A_timing_set_after_it_wins()
    {
        var configuration = Configuration(
            Scheduler(
                scheduler =>
                    scheduler.FastInDevelopment().DefaultRetryDelay(TimeSpan.FromSeconds(9)),
                "Development"
            )
        );

        configuration.DefaultRetryDelay.Should().Be(TimeSpan.FromSeconds(9));
    }

    private static ServiceCollection Scheduler(
        Func<SchedulerConfigurationBuilder, SchedulerConfigurationBuilder> configure,
        string? environment = null
    )
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (environment is not null)
            services.AddSingleton<IHostEnvironment>(new NamedEnvironment(environment));
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UsePostgres(ConnectionString))
                .AddMediator(typeof(AssemblyMarker).Assembly)
                .AddScheduler(configure)
        );
        return services;
    }

    private static SchedulerConfiguration Configuration(IServiceCollection services) =>
        (SchedulerConfiguration)(
            services
                .Last(d => d.ServiceType == typeof(SchedulerConfiguration))
                .ImplementationInstance
            ?? throw new InvalidOperationException("No scheduler configuration was registered.")
        );

    private sealed class NamedEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
