using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Trax.StateMachine.Persistence;

/// <summary>What the host gives a move besides its context and input: the time, and the lookups its rules read.</summary>
internal static class MoveFacts
{
    /// <summary>
    /// The facts of moving <paramref name="snapshot"/> on <paramref name="trigger"/>: the container's clock (the
    /// system's for one that registered none), and each lookup the move's guards and checks read, resolved in a scope
    /// of its own so a lookup may read the database. A delegate lookup is given <paramref name="owner"/>, the
    /// instance's owner, never the caller.
    /// </summary>
    public static async ValueTask<Facts> Gather<TState, TTrigger>(
        BuiltMachine<TState, TTrigger> built,
        Snapshot snapshot,
        string trigger,
        JsonNode? input,
        MachineLookupOwner owner,
        IServiceProvider services,
        CancellationToken cancellationToken
    )
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        var now = (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
        var names = built.LookupsFor(snapshot.State, trigger);
        if (names.Count == 0)
            return new Facts(now);
        var lookups = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var scope = services.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            foreach (var name in names)
            {
                if (built.LookupParameters.TryGetValue(name, out var from))
                {
                    var (ran, value) = await DelegateLookup
                        .Run(
                            name,
                            RegisteredDelegate(scope.ServiceProvider, name),
                            from,
                            snapshot.Context,
                            owner,
                            scope.ServiceProvider,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    // A field that is null or does not parse gives no value at all, so every rule reading it fails.
                    if (ran)
                        lookups[name] = value;
                    continue;
                }
                var lookup = (IMachineLookup)
                    ActivatorUtilities.GetServiceOrCreateInstance(
                        scope.ServiceProvider,
                        built.Lookups[name]
                    );
                lookups[name] = await lookup
                    .LookAsync(
                        (JsonObject)snapshot.Context.DeepClone(),
                        input?.DeepClone(),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
        }
        return new Facts(now) { Lookups = lookups };
    }

    // The delegate the host registered for a lookup. A machine that reads one the host never registered fails the
    // move rather than reading nothing.
    private static Delegate RegisteredDelegate(IServiceProvider services, string name) =>
        services.GetService<StateMachineOptions>()?.LookupDelegates.GetValueOrDefault(name)
        ?? throw new InvalidOperationException(
            $"A machine reads the lookup '{name}', and the host registers no delegate for it. Register one with "
                + $"AddStateMachines(o => o.Lookup(\"{name}\", ...))."
        );
}
