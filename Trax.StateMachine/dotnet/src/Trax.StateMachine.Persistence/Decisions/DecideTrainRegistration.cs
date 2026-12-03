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
    /// decisions, the train that asks them, the check that every decider they name is registered, and the budget
    /// <paramref name="budget"/> configures over the defaults.
    /// </summary>
    /// <exception cref="ArgumentException">The budget is out of range, or names a decision the host file does not declare.</exception>
    internal static void Register(
        IServiceCollection services,
        HostFile host,
        Action<DecisionBudgetOptions>? budget = null
    )
    {
        var decisions = DecisionCatalog.Of(host);
        var options = new DecisionBudgetOptions();
        budget?.Invoke(options);
        options.Validate();
        // A budget for a decision the host file does not declare is a misspelling, and would leave the decision it
        // meant on the default budget, so the host is refused rather than started.
        if (
            options
                .Named.Where(n => decisions?.Named(n) is null)
                .Order(StringComparer.Ordinal)
                .ToList() is
            { Count: > 0 } unknown
        )
            throw new ArgumentException(
                "StateMachineOptions.DecisionBudget gives a budget to "
                    + string.Join(", ", unknown.Select(n => $"'{n}'"))
                    + ", which the host file does not declare. Use a decision's name as the lexicon declares it.",
                nameof(budget)
            );
        if (decisions is null || Served(services))
            return;
        services.AddSingleton(decisions);
        services.AddSingleton(options);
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
