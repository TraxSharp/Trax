using System.Text.Json.Nodes;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Trax.StateMachine.Persistence;

namespace Trax.Api.GraphQL.TypeModules;

/// <summary>
/// <c>availableEvents</c>, on every machine answer (<c>get</c>, <c>start</c>, each event) and on each event of its
/// push: the events the caller of this answer may send now, each spelled as its field under the machine
/// (<c>CancelBuild</c> is <c>cancelBuild</c>). The engine works them out (<see cref="IMachineAvailableEvents"/>) from
/// the instance's state, its guards on the context and the caller's own rule for each event, read when the field is
/// resolved, so each subscriber of a push is answered by its own rules. An answer that carries no instance offers none.
/// </summary>
internal static class MachineAvailableEventsField
{
    /// <summary>The field's name.</summary>
    public const string Name = "availableEvents";

    private const string LoggerCategory = "Trax.Api.GraphQL.Machines";

    /// <summary>Adds the field to an answer type whose instance <paramref name="instance"/> reads off the parent.</summary>
    public static void Add<TParent>(
        IObjectTypeDescriptor d,
        IMachine machine,
        Func<TParent, (string? State, JsonObject? Context)> instance
    ) =>
        d.Field(Name)
            .Type<NonNullType<ListType<NonNullType<StringType>>>>()
            .Description(
                "The events you may send to the instance now, each named as its field under the machine: an edge "
                    + "leaves the state on it, the context does not rule out its guard, and your rule for it admits "
                    + "you. A guard that turns on the event's input does not hide it. Empty when the answer carries "
                    + "no instance."
            )
            .Resolve(ctx =>
            {
                var (state, context) = instance(ctx.Parent<TParent>());
                return ResolveAsync(ctx, machine, state, context);
            });

    private static async Task<IReadOnlyList<string>> ResolveAsync(
        IResolverContext ctx,
        IMachine machine,
        string? state,
        JsonObject? context
    )
    {
        if (
            state is null
            || context is null
            || ctx.Services.GetService<IMachineAvailableEvents>() is not { } events
            || ctx.Services.GetService<ISnapshotPrincipal>()?.CurrentUserKey is not { } userKey
            || string.IsNullOrWhiteSpace(userKey)
        )
            return [];

        var caller = CallerRules.Client(userKey, ctx.Services.GetService<ICallerAuthorization>());
        try
        {
            var triggers = await events
                .Of(machine, state, context, caller, ctx.RequestAborted)
                .ConfigureAwait(false);
            return triggers.Select(MachineSurface.EventField).ToList();
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException
                || !ctx.RequestAborted.IsCancellationRequested
            )
        {
            // A policy the host evaluates failed. The answer stands; the events are left out rather than guessed.
            ctx.Services.GetService<ILoggerFactory>()
                ?.CreateLogger(LoggerCategory)
                .LogError(
                    ex,
                    "Working out the events the caller may send to {Machine} failed.",
                    machine.Name
                );
            return [];
        }
    }
}
