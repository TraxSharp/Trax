using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Trax.StateMachine;

/// <summary>
/// The child machine a spawning state starts, as <see cref="IStateBuilder{TState,TTrigger}.Spawns{TChild,TContext,TOutput}"/>
/// declares it. The persistence layer resolves <see cref="ChildMachine"/> among the machines the host registers.
/// </summary>
/// <param name="ChildMachine">The child machine's class.</param>
/// <param name="ChildIdField">The parent context field the server writes the child's id into.</param>
/// <param name="CreateChildContext">Builds the child's initial context from the parent's, or null for the child's own.</param>
internal sealed record SpawnDefinition(
    Type ChildMachine,
    string ChildIdField,
    Func<JsonObject, JsonObject>? CreateChildContext
)
{
    /// <summary>
    /// The child machine's id, for a machine replayed from its IR, whose class is the same for every machine; null
    /// when <see cref="ChildMachine"/> names it.
    /// </summary>
    internal string? ChildMachineId { get; init; }

    /// <summary>The child as a message names it: its id, or its class's name.</summary>
    internal string ChildName => ChildMachineId ?? ChildMachine.Name;

    /// <summary>Whether a machine of <paramref name="type"/> with the id <paramref name="id"/> is this child.</summary>
    internal bool Is(Type type, string id) =>
        ChildMachineId is { } childId
            ? string.Equals(childId, id, StringComparison.Ordinal)
            : type == ChildMachine;
}
