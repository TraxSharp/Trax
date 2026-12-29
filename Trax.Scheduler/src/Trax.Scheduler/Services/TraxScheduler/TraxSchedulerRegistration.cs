using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Trax.Mediator.Services.TrainAuthorization;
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
    /// The key the runner-only registration builds its <see cref="TraxScheduler"/> under. Private,
    /// so the concrete type is not resolvable on a host that only called <c>AddTraxJobRunner</c>;
    /// a scheduler resolved there always comes through the factory <see cref="TryAdd"/> registers.
    /// </summary>
    private static readonly object RunnerKey = new();

    /// <summary>The key <see cref="TryAddConcrete"/> builds the host's <see cref="TraxScheduler"/> under.</summary>
    private static readonly object HostKey = new();

    /// <summary>
    /// Registers <see cref="TraxScheduler"/> for <c>AddScheduler</c>, unless the host registered
    /// one. A scheduler resolved as the concrete type, in a scope where <see cref="ITraxScheduler"/>
    /// was never resolved, has no caller; it is handed the host's authorization service, which it
    /// asks about every train as an unknown caller.
    /// </summary>
    public static void TryAddConcrete(IServiceCollection services)
    {
        services.TryAddKeyedScoped<TraxScheduler>(HostKey);
        services.TryAddScoped(sp =>
        {
            var scheduler = sp.GetRequiredKeyedService<TraxScheduler>(HostKey);
            scheduler.UnknownCaller ??= sp.GetService<ITrainAuthorizationService>();
            return scheduler;
        });
    }

    /// <summary>
    /// Registers <see cref="ITraxScheduler"/> unless one is already registered, so a train on a
    /// runner-only host that triggers a manifest or requeues a dead letter is authorized for the
    /// manifest's train. The <see cref="TraxScheduler"/> it wraps is the host's own registration
    /// when <c>AddScheduler</c> made one, otherwise one built under a private key.
    /// </summary>
    public static void TryAdd(IServiceCollection services)
    {
        services.TryAddKeyedScoped<TraxScheduler>(RunnerKey);
        services.TryAddScoped<ITraxScheduler>(sp =>
            Configure(
                sp.GetService<TraxScheduler>()
                    ?? sp.GetRequiredKeyedService<TraxScheduler>(RunnerKey),
                sp
            )
        );
    }

    /// <summary>
    /// The scheduler from <paramref name="services"/>, handed what its dead-letter requeue resumes
    /// runs with (when the host registered it) and the services a trigger or a requeue authorizes
    /// its caller with, for the manifest's train (central ADR 0017).
    /// </summary>
    public static ITraxScheduler Create(IServiceProvider services) =>
        Configure(services.GetRequiredService<TraxScheduler>(), services);

    private static TraxScheduler Configure(TraxScheduler scheduler, IServiceProvider services)
    {
        scheduler.RetryResume ??= services.GetService<RetryResume>();
        scheduler.CallerServices ??= services;
        return scheduler;
    }
}
