using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Extensions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// Where <see cref="IDecideTrain"/> is registered: only on a host whose served machines make a decision. The mediator
/// scans this assembly (<c>AddStateMachines</c> contributes it for the generic mutations), and would otherwise
/// register the train on every host that has machines, where its chain asks a decider the host never needs and the
/// decision-recording check would refuse a host that asks nothing.
/// </summary>
internal static class DecideTrainRegistration
{
    /// <summary>
    /// Registers what a host serving <paramref name="host"/> needs to ask its decisions, when it declares any: the
    /// decisions, the train that asks them, and the check that every decider they name is registered.
    /// </summary>
    internal static void Register(IServiceCollection services, HostFile host)
    {
        if (DecisionCatalog.Of(host) is not { } decisions || Served(services))
            return;
        services.AddSingleton(decisions);
        services.AddScopedTraxRoute<IDecideTrain, DecideTrain>();
        services.AddHostedService<DecidersStartupValidator>();
    }

    /// <summary>
    /// Whether the scan of an assembly registers <paramref name="implementation"/> on the host
    /// <paramref name="services"/> describes: every train but <see cref="DecideTrain"/>, and that one only where a
    /// decision is served.
    /// </summary>
    internal static bool Scanned(Type implementation, IServiceCollection services) =>
        implementation != typeof(DecideTrain) || Served(services);

    /// <summary>Whether the host <paramref name="services"/> describes serves a decision.</summary>
    internal static bool Served(IServiceCollection services) =>
        services.Any(d => d.ServiceType == typeof(DecisionCatalog));
}
