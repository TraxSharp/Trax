using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Scheduler.Services.JobSubmitter;

namespace Trax.Scheduler.Configuration;

public partial class SchedulerConfigurationBuilder
{
    /// <summary>The retry delay <see cref="FastInDevelopment"/> sets: 5 seconds.</summary>
    internal static readonly TimeSpan DevelopmentRetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>The longest retry delay <see cref="FastInDevelopment"/> sets: 30 seconds.</summary>
    internal static readonly TimeSpan DevelopmentMaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>The job timeout <see cref="FastInDevelopment"/> sets: 30 seconds.</summary>
    internal static readonly TimeSpan DevelopmentJobTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The stale in-progress timeout <see cref="FastInDevelopment"/> sets: 1 minute.</summary>
    internal static readonly TimeSpan DevelopmentStaleInProgressTimeout = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Queues every job in the database for separate worker processes to run, and runs none in
    /// this process: the database-backed submitter is registered without the local worker pool.
    /// </summary>
    /// <remarks>
    /// For a hub that schedules and a worker (<c>AddTraxWorker</c>) that runs. Without it a
    /// scheduler on a database also starts local workers, and the hub runs jobs itself. Takes the
    /// place of <c>OverrideSubmitter(s =&gt; s.AddScoped&lt;IJobSubmitter, PostgresJobSubmitter&gt;())</c>.
    /// The scheduler refuses to build without a database provider (<c>UsePostgres</c> or
    /// <c>UseSqlite</c>), since no worker could read the queue.
    /// </remarks>
    /// <returns>The builder for method chaining</returns>
    public SchedulerConfigurationBuilder QueueForWorkers()
    {
        _taskServerRegistration = services =>
        {
            if (!_parentBuilder.HasDatabaseProvider)
                throw new InvalidOperationException(
                    "QueueForWorkers() queues jobs in the database for worker processes, and this "
                        + "host has no database provider. Call UsePostgres() or UseSqlite() in "
                        + "AddEffects, as every worker does."
                );
            services.AddScoped<IJobSubmitter, PostgresJobSubmitter>();
        };
        return this;
    }

    /// <summary>
    /// In a Development host, retries come seconds apart and a stuck run is given up on within a
    /// minute, so they can be watched: a retry delay of 5 seconds, at most 30 seconds between
    /// retries, a job timeout of 30 seconds, and a stale in-progress timeout of 1 minute. Anywhere
    /// else it changes nothing.
    /// </summary>
    /// <remarks>
    /// The environment is the <see cref="IHostEnvironment"/> already registered when this is called,
    /// as a host builder registers it. A service collection with none counts as not Development.
    /// A later call to <see cref="DefaultRetryDelay"/>, <see cref="MaxRetryDelay"/>,
    /// <see cref="DefaultJobTimeout"/> or <see cref="StaleInProgressTimeout"/> overrides the value
    /// it set.
    /// </remarks>
    /// <returns>The builder for method chaining</returns>
    public SchedulerConfigurationBuilder FastInDevelopment()
    {
        var environment =
            ServiceCollection
                .LastOrDefault(d => d.ServiceType == typeof(IHostEnvironment))
                ?.ImplementationInstance as IHostEnvironment;
        if (environment?.IsDevelopment() != true)
            return this;

        return DefaultRetryDelay(DevelopmentRetryDelay)
            .MaxRetryDelay(DevelopmentMaxRetryDelay)
            .DefaultJobTimeout(DevelopmentJobTimeout)
            .StaleInProgressTimeout(DevelopmentStaleInProgressTimeout);
    }
}
