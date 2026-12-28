using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Services.SchedulerLiveness;

namespace Trax.Scheduler.Extensions;

/// <summary>
/// The health endpoints a Trax hub or worker serves to its orchestrator: liveness and readiness,
/// anonymous, answering with the status alone.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/add-trax-health-checks">SDK reference</seealso>
public static class TraxHealthChecksExtensions
{
    /// <summary>The tag of the checks <see cref="LivePath"/> runs.</summary>
    public const string LiveTag = "live";

    /// <summary>The tag of the checks <see cref="ReadyPath"/> runs.</summary>
    public const string ReadyTag = "ready";

    /// <summary>Where <see cref="MapTraxHealthChecks"/> serves liveness.</summary>
    public const string LivePath = "/health/live";

    /// <summary>Where <see cref="MapTraxHealthChecks"/> serves readiness.</summary>
    public const string ReadyPath = "/health/ready";

    /// <summary>
    /// Registers health checks with Trax's liveness check, <c>trax-live</c>, tagged
    /// <see cref="LiveTag"/>. On a hub whose scheduler runs a JobDispatcher it is
    /// <c>AddTraxSchedulerLiveness</c>: unhealthy when the dispatcher stops completing polling
    /// cycles. In a process with no dispatcher, a worker, it is healthy whenever the process
    /// answers. Which one applies is decided when the check runs, from the finished container, so
    /// it does not depend on the order of registration.
    /// </summary>
    /// <returns>The health-checks builder, to add readiness checks tagged <see cref="ReadyTag"/>.</returns>
    public static IHealthChecksBuilder AddTraxHealthChecks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services
            .AddHealthChecks()
            .Add(
                new HealthCheckRegistration(
                    "trax-live",
                    LivenessCheck,
                    HealthStatus.Unhealthy,
                    [LiveTag]
                )
            );
    }

    /// <summary>
    /// Maps <see cref="LivePath"/> to the checks tagged <see cref="LiveTag"/> and
    /// <see cref="ReadyPath"/> to those tagged <see cref="ReadyTag"/>, both anonymous. Each answers
    /// with the status alone (<c>Healthy</c>, <c>Degraded</c> or <c>Unhealthy</c>, as text), never a
    /// check's description or data, so an anonymous caller learns nothing about queue depth,
    /// failures or the database. A path with no checks tagged for it answers <c>Healthy</c>.
    /// </summary>
    /// <returns><paramref name="endpoints"/>, for chaining.</returns>
    public static IEndpointRouteBuilder MapTraxHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapHealthChecks(LivePath, StatusOnly(LiveTag)).AllowAnonymous();
        endpoints.MapHealthChecks(ReadyPath, StatusOnly(ReadyTag)).AllowAnonymous();
        return endpoints;
    }

    private static IHealthCheck LivenessCheck(IServiceProvider services) =>
        services.GetService<ISchedulerLivenessMonitor>() is { } monitor
            ? new SchedulerLivenessHealthCheck(
                monitor,
                services.GetRequiredService<SchedulerConfiguration>(),
                services.GetRequiredService<TimeProvider>()
            )
            : new ProcessUpHealthCheck();

    private static HealthCheckOptions StatusOnly(string tag) =>
        new() { Predicate = check => check.Tags.Contains(tag), ResponseWriter = WriteStatusAsync };

    private static Task WriteStatusAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(report.Status.ToString(), context.RequestAborted);
    }
}
