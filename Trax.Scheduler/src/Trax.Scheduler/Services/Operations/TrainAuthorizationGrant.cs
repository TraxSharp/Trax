using System.Collections.Frozen;
using Microsoft.Extensions.DependencyInjection;
using Trax.Mediator.Exceptions;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Scheduler.Services.Operations;

/// <summary>
/// The trains a caller may run, decided while the caller's request is in hand, for work that
/// outlives the request: a requeue-all of the dead letters, or a bulk operation that triggers
/// manifests or requeues dead letters. A manifest trigger and a dead-letter requeue authorize the
/// caller for the manifest's train as a queue does (central ADR 0017), and a background job has no
/// request to authorize against, so the job captures a grant when it starts and applies it while it
/// runs; inside <see cref="Apply"/> the grant decides instead of the train authorization service.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/train-authorization-grant">SDK reference</seealso>
public sealed class TrainAuthorizationGrant
{
    private static readonly AsyncLocal<TrainAuthorizationGrant?> Ambient = new();

    private readonly FrozenSet<string> _permitted;

    private TrainAuthorizationGrant(IEnumerable<string> permitted) =>
        _permitted = permitted.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The grant applied on this async flow, or <see langword="null"/>.</summary>
    internal static TrainAuthorizationGrant? Current => Ambient.Value;

    /// <summary>
    /// Authorizes the current caller for every train the host registers, as a queue of each would,
    /// and keeps those it passes. Call it on the caller's own flow (inside the request), never from
    /// the background work the grant is for: there it would see no caller and grant only what a
    /// caller with no identity may run.
    /// </summary>
    /// <param name="services">The request's services; the train discovery and authorization service come from them.</param>
    /// <param name="ct">Cancels the capture.</param>
    /// <returns>The trains the caller may run, by interface FullName.</returns>
    public static async Task<TrainAuthorizationGrant> CaptureAsync(
        IServiceProvider services,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        var permitted = new List<string>();
        var registrations = services.GetService<ITrainDiscoveryService>()?.DiscoverTrains() ?? [];
        foreach (var registration in registrations)
        {
            try
            {
                await CallerTrainAuthorization
                    .AuthorizeAsync(services, registration, ct)
                    .ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            catch (TrainAuthorizationNotConfiguredException)
            {
                continue;
            }

            if (registration.ServiceType.FullName is { } name)
                permitted.Add(name);
        }

        return new TrainAuthorizationGrant(permitted);
    }

    /// <summary>Whether the grant lets its caller run the train with this interface FullName.</summary>
    /// <param name="trainName">The train's interface FullName.</param>
    public bool Permits(string trainName) => _permitted.Contains(trainName);

    /// <summary>
    /// Applies the grant to the current async flow until the returned handle is disposed: every
    /// manifest trigger and dead-letter requeue on the flow is authorized by the grant. Open it on
    /// the background flow the work runs on, in a <see langword="using"/>.
    /// </summary>
    /// <returns>The handle that restores the flow's previous grant when disposed.</returns>
    public IDisposable Apply()
    {
        var previous = Ambient.Value;
        Ambient.Value = this;
        return new Restore(previous);
    }

    private sealed class Restore(TrainAuthorizationGrant? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Ambient.Value = previous;
        }
    }
}
