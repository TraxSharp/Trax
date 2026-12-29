using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Trax.Effect.Configuration.ClientExport;

namespace Trax.Effect.Configuration.Deploy;

/// <summary>
/// Whether this process was started only to run the host's startup checks (<c>--trax-check</c>), and the checks
/// themselves. A process started with it runs every <see cref="ITraxStartupCheck"/> the host registers and exits
/// through <c>RunTraxAsync</c>: zero when the host would start, the refusal and non-zero when it would not. It opens no
/// database, so it can be run anywhere the app builds, and a host that serves anyway refuses to start.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/trax-check">SDK reference</seealso>
public static class TraxCheck
{
    /// <summary>The argument that asks the process to run its startup checks and exit.</summary>
    public const string Argument = "--trax-check";

    private static readonly Lazy<bool> ProcessRequested = new(() =>
        RequestedIn(Environment.GetCommandLineArgs())
    );

    /// <summary>Whether the process was started with <see cref="Argument"/>.</summary>
    public static bool Requested => ProcessRequested.Value;

    /// <summary>Whether <paramref name="args"/> contain <see cref="Argument"/>.</summary>
    public static bool RequestedIn(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Contains(Argument, StringComparer.Ordinal);
    }

    /// <summary>
    /// Runs every <see cref="ITraxStartupCheck"/> registered in <paramref name="services"/>, in registration order, as
    /// the host runs them before it starts, and throws the first refusal. Starts no other hosted service.
    /// </summary>
    /// <param name="services">The host's services, or a container built the way the host builds its own.</param>
    /// <param name="cancellationToken">Stops the checks.</param>
    public static async Task RunAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        foreach (var check in services.GetServices<IHostedService>().OfType<ITraxStartupCheck>())
        {
            if (check is IHostedLifecycleService lifecycle)
                await lifecycle.StartingAsync(cancellationToken).ConfigureAwait(false);
            else
                await ((IHostedService)check).StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether a data provider skips its database for a check. When it does, it also registers the gate that refuses
    /// to serve, so a host that does not take the check through <c>RunTraxAsync</c> never answers on an unmigrated
    /// database.
    /// </summary>
    internal static bool SkipsDatabase(IServiceCollection services, bool? requested = null)
    {
        if (!(requested ?? Requested))
            return false;
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, CheckServeGate>());
        return true;
    }
}
