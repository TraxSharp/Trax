using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Trax.StateMachine.Features;

internal sealed record GlossaryTrigger(
    string Name,
    string Phrase,
    JsonArray Input,
    IReadOnlyList<string> InputNames,
    JsonObject? Reduce
)
{
    /// <summary>The run-once effect a send of the trigger runs, or null.</summary>
    internal GlossaryEffect? Effect { get; init; }

    /// <summary>
    /// The guard that decides the trigger, when more than one could: its edges take it, and it must hold on every move
    /// and fail on every refusal the scenarios show.
    /// </summary>
    internal string? Guard { get; init; }

    /// <summary>
    /// The guards the trigger also needs after <see cref="Guard"/>, in order: its edges take each as a check, with the
    /// message of the scenarios refused because that guard fails.
    /// </summary>
    internal IReadOnlyList<string> Checks { get; init; } = [];

    /// <summary>
    /// The actors whose people fire the trigger on every owner's instances (<c>Moved by:</c>), each also a reader of the
    /// machine (<c>Read by:</c>); empty when only an owner fires it, on their own.
    /// </summary>
    internal IReadOnlyList<string> MovedBy { get; init; } = [];
}
