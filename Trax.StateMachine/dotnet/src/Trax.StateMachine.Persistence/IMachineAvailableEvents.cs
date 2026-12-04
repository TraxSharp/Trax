using System.Text.Json.Nodes;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// The events a caller may send to a machine instance now, worked out on the server: each client event with an edge
/// out of the instance's state, whose guard the instance's context does not rule out, and whose rule admits the caller,
/// the same rule a send of it is checked against. Outcome, timer and server-only triggers are never listed. A guard that
/// turns on the event's input, or on a custom rule's handler, cannot be decided before the input is sent, so it does
/// not hide its event; the send is still checked in full. Trax.Api serves the answer as <c>availableEvents</c> on every
/// machine answer.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/persistence-ports#imachineavailableevents">SDK reference</seealso>
public interface IMachineAvailableEvents
{
    /// <summary>
    /// The trigger names, as the machine declares them, that <paramref name="actor"/> may send to an instance of
    /// <paramref name="machine"/> in <paramref name="state"/> with <paramref name="context"/>, in the order the machine
    /// declares its triggers. Empty for a system-owned machine, an actor that names no user, an unknown state, and a
    /// machine that is not a <see cref="Machine{TState,TTrigger}"/>. Reads nothing from the store. Never throws for a
    /// caller's rule that refuses; a policy rule is evaluated through the actor.
    /// </summary>
    /// <param name="machine">The machine the instance belongs to.</param>
    /// <param name="state">The state the instance is in.</param>
    /// <param name="context">The instance's context; it is not modified.</param>
    /// <param name="actor">The caller, as a send of any of the events would be checked.</param>
    /// <param name="cancellationToken">Cancels a policy evaluation.</param>
    Task<IReadOnlyList<string>> Of(
        IMachine machine,
        string state,
        JsonObject context,
        Actor actor,
        CancellationToken cancellationToken = default
    );
}
