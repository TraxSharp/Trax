using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Trax.StateMachine.Persistence;

/// <summary>What the host gives a move besides its context and input: the time, and the lookups its rules read.</summary>
internal static class MoveFacts
{
    /// <summary>
    /// The facts of moving <paramref name="snapshot"/> on <paramref name="trigger"/>: the container's clock (the
    /// system's for one that registered none), and each lookup the move's guards and checks read, resolved in a scope
    /// of its own so a lookup may read the database.
    /// </summary>
    public static async ValueTask<Facts> Gather<TState, TTrigger>(
        BuiltMachine<TState, TTrigger> built,
        Snapshot snapshot,
        string trigger,
        JsonNode? input,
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
}
