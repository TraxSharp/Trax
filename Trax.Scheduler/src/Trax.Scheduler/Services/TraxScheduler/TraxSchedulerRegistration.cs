using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Trax.Scheduler.Trains.ManifestManager.Utilities;

namespace Trax.Scheduler.Services.TraxScheduler;

/// <summary>
/// Builds the container's <see cref="ITraxScheduler"/>, for <c>AddScheduler</c> and
/// <c>AddTraxJobRunner</c> alike, so a scheduler resolved on either kind of host authorizes its
/// callers the same way.
/// </summary>
internal static class TraxSchedulerRegistration
{
    /// <summary>
    /// Registers <see cref="ITraxScheduler"/> through <see cref="Create"/> unless one is already
    /// registered, so a train on a runner-only host that triggers a manifest or requeues a dead
    /// letter is authorized for the manifest's train.
    /// </summary>
    public static void TryAdd(IServiceCollection services)
    {
        services.TryAddScoped<TraxScheduler>();
        services.TryAddScoped<ITraxScheduler>(Create);
    }

    /// <summary>
    /// The scheduler from <paramref name="services"/>, handed what its dead-letter requeue resumes
    /// runs with (when the host registered it) and the services a trigger or a requeue authorizes
    /// its caller with, for the manifest's train (central ADR 0017).
    /// </summary>
    public static ITraxScheduler Create(IServiceProvider services)
    {
        var scheduler = services.GetRequiredService<TraxScheduler>();
        scheduler.RetryResume ??= services.GetService<RetryResume>();
        scheduler.CallerServices ??= services;
        return scheduler;
    }
}
