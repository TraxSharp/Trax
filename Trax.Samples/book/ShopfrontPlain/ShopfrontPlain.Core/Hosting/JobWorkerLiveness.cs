using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ShopfrontPlain.Hosting;

// Live while the work loop still comes round.
public sealed class JobWorkerLiveness(JobWorker worker, TimeProvider clock) : IHealthCheck
{
    private static readonly TimeSpan Stalled = TimeSpan.FromMinutes(1);

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            clock.GetUtcNow() - worker.LastPassAt < Stalled
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("The work loop has not come round for a minute.")
        );
}
