using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Trax.Scheduler.Services.SchedulerLiveness;

/// <summary>
/// The liveness check of a process that runs no JobDispatcher, a worker: answering is the whole
/// check. A process that cannot answer is restarted by its probe; one that answers is alive.
/// </summary>
internal sealed class ProcessUpHealthCheck : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    ) => Task.FromResult(HealthCheckResult.Healthy("No JobDispatcher runs in this process."));
}
