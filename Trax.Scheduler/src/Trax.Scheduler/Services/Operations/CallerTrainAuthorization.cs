using Microsoft.Extensions.DependencyInjection;
using Trax.Mediator.Configuration;
using Trax.Mediator.Exceptions;
using Trax.Mediator.Services.TrainAuthorization;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrustedExecution;

namespace Trax.Scheduler.Services.Operations;

/// <summary>
/// Whether the caller may start a run of a train, decided as
/// <c>ITrainExecutionService.QueueAsync</c> decides it before it reads anything. The operations
/// service and the scheduler apply it to the paths that queue a run without the mediator: a
/// manifest trigger and a dead-letter requeue (central ADR 0017). The ManifestManager's scheduled
/// enqueue and a dormant dependent never come here.
/// </summary>
internal static class CallerTrainAuthorization
{
    /// <summary>
    /// The note a batch gives a manifest or dead letter it skipped because the caller may not run
    /// its train. It names nothing the caller could not already read on the operations surface.
    /// </summary>
    public const string Refusal = OperationsService.CallerMayNotRunTrainNote;

    /// <summary>
    /// Authorizes the caller for <paramref name="registration"/>. Under a
    /// <see cref="TrainAuthorizationGrant"/> the grant decides, since the work outlived the
    /// request whose caller it was captured from. Otherwise the registered
    /// <see cref="ITrainAuthorizationService"/> decides; with none, a trusted scope passes, and a
    /// train declaring <c>[TraxAuthorize]</c> is refused as unconfigured unless the host opted out
    /// with <c>AllowMissingAuthorizationService()</c>.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The caller may not run the train.</exception>
    /// <exception cref="TrainAuthorizationNotConfiguredException">
    /// The train declares <c>[TraxAuthorize]</c> and nothing on the host enforces it.
    /// </exception>
    public static async Task AuthorizeAsync(
        IServiceProvider? services,
        TrainRegistration registration,
        CancellationToken ct
    )
    {
        if (TrainAuthorizationGrant.Current is { } grant)
        {
            if (!grant.Permits(registration.ServiceType.FullName ?? registration.ServiceTypeName))
                throw new UnauthorizedAccessException(
                    $"The caller may not run train '{registration.ServiceTypeName}'."
                );
            return;
        }

        if (services?.GetService<ITrainAuthorizationService>() is { } authorization)
        {
            await authorization.AuthorizeAsync(registration, ct).ConfigureAwait(false);
            return;
        }

        if (services?.GetService<ITrustedExecutionScope>() is { IsTrusted: true })
            return;

        if (
            registration.HasAuthorizeAttribute
            && services?.GetService<MediatorConfiguration>()
                is not { AllowMissingAuthorizationService: true }
        )
            throw new TrainAuthorizationNotConfiguredException(
                registration.ServiceType.FullName ?? registration.ServiceTypeName,
                $"Train '{registration.ServiceTypeName}' declares [TraxAuthorize] but no "
                    + "ITrainAuthorizationService is registered."
            );
    }

    /// <summary>
    /// Authorizes the caller for the train a manifest names (<c>Manifest.Name</c>, the interface
    /// FullName, or the class's as a lenient fallback). A train this host does not register cannot
    /// be checked, so it is refused outside a trusted scope: nothing here can run it either.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The caller may not run the train.</exception>
    /// <exception cref="TrainAuthorizationNotConfiguredException">
    /// The train declares <c>[TraxAuthorize]</c> and nothing on the host enforces it.
    /// </exception>
    public static Task AuthorizeAsync(
        IServiceProvider? services,
        ITrainDiscoveryService? discovery,
        string trainName,
        CancellationToken ct
    )
    {
        if (Find(discovery, trainName) is { } registration)
            return AuthorizeAsync(services, registration, ct);

        if (
            TrainAuthorizationGrant.Current is null
            && services?.GetService<ITrustedExecutionScope>() is { IsTrusted: true }
        )
            return Task.CompletedTask;

        throw new UnauthorizedAccessException(
            $"Train '{trainName}' is not registered on this host, so whether the caller may run it "
                + "cannot be checked."
        );
    }

    /// <summary>
    /// Whether the caller may run <paramref name="trainName"/>: <see langword="true"/> when
    /// <see cref="AuthorizeAsync(IServiceProvider?, ITrainDiscoveryService?, string, CancellationToken)"/>
    /// returns, <see langword="false"/> when it refuses. For a batch, which skips what it may not
    /// touch rather than failing as a whole.
    /// </summary>
    public static async Task<bool> MayRunAsync(
        IServiceProvider? services,
        ITrainDiscoveryService? discovery,
        string trainName,
        CancellationToken ct
    )
    {
        try
        {
            await AuthorizeAsync(services, discovery, trainName, ct).ConfigureAwait(false);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (TrainAuthorizationNotConfiguredException)
        {
            return false;
        }
    }

    /// <summary>
    /// The train names among <paramref name="trainNames"/> the caller may not run, each decided
    /// once.
    /// </summary>
    public static async Task<HashSet<string>> RefusedAsync(
        IServiceProvider? services,
        ITrainDiscoveryService? discovery,
        IEnumerable<string> trainNames,
        CancellationToken ct
    )
    {
        var refused = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in trainNames.Distinct(StringComparer.Ordinal))
            if (!await MayRunAsync(services, discovery, name, ct).ConfigureAwait(false))
                refused.Add(name);
        return refused;
    }

    /// <summary>
    /// The registration a manifest's train name names: by interface FullName, the canonical name
    /// (central ADR 0007), or by the class's FullName.
    /// </summary>
    public static TrainRegistration? Find(ITrainDiscoveryService? discovery, string trainName) =>
        discovery
            ?.DiscoverTrains()
            .FirstOrDefault(r =>
                string.Equals(r.ServiceType.FullName, trainName, StringComparison.Ordinal)
            )
        ?? discovery
            ?.DiscoverTrains()
            .FirstOrDefault(r =>
                string.Equals(r.ImplementationType.FullName, trainName, StringComparison.Ordinal)
            );
}
