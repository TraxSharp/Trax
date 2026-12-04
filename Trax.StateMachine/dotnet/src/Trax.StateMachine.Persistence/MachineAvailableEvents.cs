using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// <see cref="IMachineAvailableEvents"/> over the engine: the triggers the machine opens from the state on the
/// context, each kept only when the caller's rule admits it, as the draft service's own check would. An instance named
/// by id is read through the machine's draft service, under the <c>get</c> rule, in a scope of its own, so the service
/// is a singleton that host code can ask from anywhere, a background service included.
/// </summary>
internal sealed class MachineAvailableEvents(IServiceScopeFactory scopes) : IMachineAvailableEvents
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>?> Of(
        IMachine machine,
        Guid id,
        Actor actor,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(machine);
        var scope = scopes.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        if (
            scope
                .ServiceProvider.GetRequiredService<ISnapshotMachineRegistry>()
                .Service(machine.Name)
            is not { } drafts
        )
            return null;
        return await drafts.Load(actor, id, cancellationToken).ConfigureAwait(false) switch
        {
            LoadResult.Loaded loaded => await Of(
                    machine,
                    loaded.Snapshot.State,
                    loaded.Snapshot.Context,
                    actor,
                    cancellationToken
                )
                .ConfigureAwait(false),
            LoadResult.Invalid => [],
            _ => null,
        };
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> Of(
        IMachine machine,
        string state,
        JsonObject context,
        Actor actor,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(context);
        if (
            machine is not IMachineInternals internals
            || internals.SystemOwned
            || actor is not Actor.Client client
            || CallerRules.UserOf(actor) is null
        )
            return [];

        var available = new List<string>();
        foreach (var trigger in internals.TriggersOpenFrom(state, context))
            if (
                await Admits(internals.Rules, client, trigger, cancellationToken)
                    .ConfigureAwait(false)
            )
                available.Add(trigger);
        return available;
    }

    // The check SnapshotDraftService.Refusal makes before a send: the event's own rule, and on a machine that declares
    // any rule, no event open by omission.
    private static async Task<bool> Admits(
        MachineRules rules,
        Actor.Client client,
        string trigger,
        CancellationToken cancellationToken
    ) =>
        rules.Events.TryGetValue(trigger, out var rule)
            ? await CallerRules.Admits(client, rule, cancellationToken).ConfigureAwait(false)
            : !rules.Any;
}
