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
    /// Registers what a host needs to ask the decisions its machines make, when they make any: those
    /// <paramref name="host"/> declares and those the C# machines in <paramref name="services"/> declare with
    /// <c>Decides</c>; the train that asks them, the check that every decider they name is registered, and the budget
    /// <paramref name="budget"/> configures over the defaults.
    /// </summary>
    /// <exception cref="ArgumentException">The budget is out of range, or names a decision no machine declares.</exception>
    /// <exception cref="InvalidOperationException">
    /// A budget is configured and no machine makes a decision, with no machines served from features.
    /// </exception>
    internal static void Register(
        IServiceCollection services,
        HostFile? host,
        Action<DecisionBudgetOptions>? budget = null
    )
    {
        var declared = Declared(services).ToList();
        if (host is null && declared.Count == 0 && budget is not null)
            throw new InvalidOperationException(
                "StateMachineOptions.DecisionBudget configures the decisions of machines served from features, and "
                    + "ServeFeatures was not called, nor does any C# machine declare Decides. Call "
                    + "ServeFeatures(\"machines/\") too, or drop DecisionBudget."
            );
        var decisions = DecisionCatalog.Of(
            (host is null ? [] : DecisionCatalog.Declared(host)).Concat(declared)
        );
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
                    + ", which no machine declares. Use a decision's name as the lexicon or the decision's [Asks] Key declares it.",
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
    /// Every decision a C# machine registered in <paramref name="services"/> declares with <c>Decides</c>, by machine
    /// and state. Read at registration, because whether the host serves a decision decides what the mediator's scan
    /// registers: a machine registered as an instance is read as it is, and one registered by its type is built with
    /// its parameterless constructor to read it. A machine the host builds from a factory, or whose type needs
    /// arguments, cannot be read here, so a decision it declares is not served and the invoke check refuses the host.
    /// A machine whose declaration does not build is left to the startup checks, which report it as they always have.
    /// </summary>
    private static IEnumerable<(
        string Machine,
        string State,
        DeclaredDecision Decision,
        DecisionSource Source
    )> Declared(IServiceCollection services)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IMachine)).ToList())
        {
            IReadOnlyDictionary<string, DeclaredDecision> decisions;
            string name;
            try
            {
                if (Probe(descriptor) is not IMachineInternals machine)
                    continue;
                decisions = machine.Decisions;
                if (decisions.Count == 0)
                    continue;
                name = ((IMachine)machine).Name;
            }
            // Whatever building the machine throws is reported by the startup checks, as it was before this read.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                continue;
            }
            foreach (var (state, decision) in decisions.OrderBy(d => d.Key, StringComparer.Ordinal))
                yield return (name, state, decision, DecisionSource.Code);
        }
    }

    private static object? Probe(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService ? null
        : descriptor.ImplementationInstance is { } instance ? instance
        : descriptor.ImplementationType is { } type
        && typeof(IMachineInternals).IsAssignableFrom(type)
        && type.GetConstructor(Type.EmptyTypes) is not null
            ? Activator.CreateInstance(type)
        : null;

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
