using System.Text.Json.Nodes;

namespace Trax.StateMachine.Features;

/// <summary>
/// The train a state invokes and its input: each train field from a context field, or from <see cref="Owner"/>.
/// </summary>
internal sealed record HostInvoke(
    string State,
    string Train,
    IReadOnlyDictionary<string, string> Input
)
{
    /// <summary>
    /// The source that gives a train field the instance owner's qualified principal id (its user key). It is the
    /// server's to set: no context holds it, so no client can write it. A system machine has no owner.
    /// </summary>
    internal const string Owner = "$owner";

    /// <summary>
    /// The decision the state makes, when <see cref="Train"/> is the library train that asks one
    /// (<see cref="DeclaredDecision.Train"/>); null for any other train.
    /// </summary>
    internal DeclaredDecision? Decision { get; init; }

    /// <summary>
    /// The id of the machine the state spawns instead of running a train, or null for a train. A spawn has no
    /// <see cref="Train"/> and no <see cref="Input"/>: the child starts with its declared context.
    /// </summary>
    internal string? Spawns { get; init; }

    /// <summary>The context field a spawn writes its child's id into; null for a train.</summary>
    internal string? ChildId { get; init; }
}
