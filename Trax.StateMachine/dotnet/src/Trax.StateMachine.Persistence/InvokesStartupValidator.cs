using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Effect.Configuration.ClientExport;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Services.JunctionEffectProviderFactory;
using Trax.Effect.Utils;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// Refuses to start a host whose machines invoke a train it cannot queue, cancel or authorize as declared. Every
/// state that invokes a train is checked once, before any hosted service starts: the host registers Trax.Mediator
/// (the launcher), stores drafts on a provider with transactions (not InMemory), registers the cancel-flag check that
/// lets leaving a state cancel its run from any host (<c>AddJunctionProgress</c>), and the train's output reaches no
/// <c>[TraxSensitive]</c> member, because the output is reduced into a context stored as plain JSON. A user-owned
/// machine may not chain runs through outcomes: no outcome of an invoking state enters another invoking state,
/// since that run would be queued with no user present to authorize it, and neither a timer nor a server-only trigger
/// (a policy's) enters an invoking state, for the same reason. The launcher then
/// checks the train itself: that it is a registered <c>ServiceTrain</c> built only from effect junctions, with no
/// deferred promotion or <c>OnQueue</c> hook, and authorized compatibly with the machine's owner.
/// </summary>
/// <remarks>
/// It runs in <see cref="StartingAsync"/>, which the host finishes for every hosted service before it calls any
/// <c>StartAsync</c>, so a refused host never starts a dispatcher. Something that starts hosted services itself and
/// calls only <c>StartAsync</c> gets the check from there.
/// </remarks>
internal sealed class InvokesStartupValidator(
    IEnumerable<IMachine> machines,
    IServiceScopeFactory scopeFactory
) : IHostedLifecycleService, ITraxStartupCheck
{
    private bool _checked;

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        _checked = true;
        var scope = scopeFactory.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var problems = machines.SelectMany(m => Problems(m, scope.ServiceProvider)).ToList();
        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"{problems.Count} problem(s) stop this host's state machines from invoking their trains:"
                    + Environment.NewLine
                    + string.Join(Environment.NewLine, problems.Select(p => "  - " + p))
            );
    }

    public Task StartAsync(CancellationToken cancellationToken) =>
        _checked ? Task.CompletedTask : StartingAsync(cancellationToken);

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// What stops <paramref name="machine"/>'s invoking states from running their trains on the host
    /// <paramref name="services"/> describes, one sentence per problem; empty when nothing does.
    /// </summary>
    internal static IReadOnlyList<string> Problems(IMachine machine, IServiceProvider services)
    {
        if (
            machine
            is not IMachineInternals { InvokedTrains: { Count: > 0 } declarations } internals
        )
            return [];

        var problems = new List<string>();
        var name = machine.Name;

        AddUnattendedRuns(problems, internals, declarations, name);

        var launcher = services.GetService<IInvokedTrainLauncher>();
        if (launcher is null)
            problems.Add(
                $"The machine '{name}' invokes trains, but Trax.Mediator is not registered with a data provider, so "
                    + "nothing can queue their runs. Call AddMediator(...) after AddStateMachines(...), with "
                    + "a data provider configured."
            );

        // InMemory registers no SQL dialect, and has no transactions to queue a run in with its advance.
        if (services.GetService<ISqlDialect>() is null)
            problems.Add(
                $"The machine '{name}' invokes trains, but the data provider is InMemory, which has no "
                    + "transactions: a run must be queued in the transaction that moves the snapshot. Use "
                    + "UsePostgres(...) or UseSqlite(...)."
            );

        if (
            !services
                .GetServices<IJunctionEffectProviderFactory>()
                .Any(f => f is ICancellationFlagCheckFactory)
        )
            problems.Add(
                $"The machine '{name}' invokes trains, but this host does not check a run's cancel flag between "
                    + "junctions, so leaving an invoking state could not stop its run on another host. Call "
                    + "AddJunctionProgress() in AddEffects(...)."
            );

        var unread = AddUnreadDecisions(problems, internals, name, services);
        foreach (var declaration in declarations)
        {
            if (TraxRedaction.ReachesSensitiveMember(declaration.OutputType))
                problems.Add(
                    InvokeRefusals.SensitiveOutput(
                        InvokeRefusals.At(name, declaration.State, declaration.TrainType),
                        declaration.OutputType
                    )
                );

            // A decision that was not read has its own refusal: the decide train it invokes is missing only because
            // of how the machine was registered.
            if (launcher is not null && !unread.Contains(declaration.State))
                problems.AddRange(launcher.Refusals(declaration, services));
        }

        return problems;
    }

    // A decision a C# machine declares is served only when AddStateMachines read it, which it does for a machine
    // registered before it, as an instance or by a type with a parameterless constructor (statemachine ADR 0006). One
    // registered after it, from a factory, or by a type whose constructor takes arguments was never read, so its state
    // would invoke a decide train the host does not serve. Returns the states so refused.
    private static HashSet<string> AddUnreadDecisions(
        List<string> problems,
        IMachineInternals internals,
        string name,
        IServiceProvider services
    )
    {
        var catalog = services.GetService<Decisions.DecisionCatalog>();
        var unread = new HashSet<string>(StringComparer.Ordinal);
        foreach (
            var (state, decision) in internals.Decisions.OrderBy(d => d.Key, StringComparer.Ordinal)
        )
        {
            if (catalog?.At(name, state) is not null)
                continue;
            unread.Add(state);
            problems.Add(
                $"The machine '{name}' decides '{decision.Name}' in {state}, but AddStateMachines did not read it, "
                    + "so this host does not serve the decision. AddStateMachines reads a C# machine's decisions when "
                    + "it registers the machines, from an IMachine registered before it as an instance or by a type "
                    + "with a parameterless constructor; this one was registered after AddStateMachines, from a "
                    + "factory, or by a type whose constructor takes arguments. Register it before "
                    + "AddStateMachines(...), as an instance (services.AddSingleton<IMachine>(new ...)) or by a "
                    + "type with a parameterless constructor."
            );
        }
        return unread;
    }

    // A user-owned machine's runs are authorized against its user, so nothing the server does with nobody present
    // (an outcome, a timer, a policy's trigger) may queue one.
    private static void AddUnattendedRuns(
        List<string> problems,
        IMachineInternals internals,
        IReadOnlyList<InvokedTrainDeclaration> declarations,
        string name
    )
    {
        // An outcome that enters another invoking state queues the next run with no user present, so it could be
        // authorized only in Trax's trusted scope. A user owns this machine's instances, and their runs are
        // authorized against them, so the chain goes through an event the user sends instead.
        if (!internals.SystemOwned)
            foreach (var chained in internals.ChainedOutcomes)
                problems.Add(
                    $"The machine '{name}' is user-owned, and the {chained.Outcome} outcome of {chained.State} "
                        + $"enters {chained.Target}, which invokes a train of its own. Its run would be queued "
                        + "with no user present to authorize it. Chain through an event the user sends (a "
                        + $"continue or retry edge into {chained.Target}), or declare the machine SystemOwned() (in a glossary, a \"system\" machine)."
                );

        // A timer is the server acting with nobody present, so on a user-owned machine it may not enter an invoking
        // state: the run would be queued for a user who never asked for it, with no one to authorize it. A timer that
        // leaves an invoking state goes through the advance's leaving path and is allowed.
        if (!internals.SystemOwned)
        {
            var invoking = declarations.Select(d => d.State).ToHashSet(StringComparer.Ordinal);
            foreach (
                var (timed, target) in internals.TimerTargets.OrderBy(
                    t => t.Key,
                    StringComparer.Ordinal
                )
            )
                if (invoking.Contains(target))
                    problems.Add(
                        $"The machine '{name}' is user-owned, and the timer of {timed} enters {target}, which "
                            + "invokes a train. Its run would be queued by the server with no user present to "
                            + "authorize it. Let an event the user sends enter it, or declare the machine "
                            + "SystemOwned() (in a glossary, a \"system\" machine)."
                    );

            // A server-only trigger is a policy's, fired with nobody present, so it may not enter one either.
            foreach (var edge in internals.ServerEdges.Where(e => invoking.Contains(e.To)))
                problems.Add(
                    $"The machine '{name}' is user-owned, and the server-only trigger {edge.Trigger} enters "
                        + $"{edge.To} from {edge.From}, which invokes a train. Its run would be queued by the "
                        + "server with no user present to authorize it. Let an event the user sends enter it, or "
                        + "declare the machine SystemOwned() (in a glossary, a \"system\" machine)."
                );
        }
    }
}
