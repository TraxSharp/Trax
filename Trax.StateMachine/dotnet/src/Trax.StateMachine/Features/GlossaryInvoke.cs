using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Trax.StateMachine.Features;

internal sealed record GlossaryInvoke(
    string State,
    string Train,
    IReadOnlyDictionary<string, string> Input,
    JsonArray Output,
    IReadOnlyList<string> OutputNames,
    IReadOnlyDictionary<string, GlossaryOutcome> Outcomes,
    IReadOnlyDictionary<string, JsonObject> Examples
)
{
    /// <summary>
    /// The decision the state makes, when it decides rather than runs a train of its own: <see cref="Train"/> is then
    /// the library train that asks it, and <see cref="DecisionOutcomes"/> the outcomes as the glossary writes them.
    /// </summary>
    internal DeclaredDecision? Decision { get; init; }

    /// <summary>A deciding state's outcomes by phrase, in the order declared; empty for a train's.</summary>
    internal IReadOnlyList<DecisionOutcome> DecisionOutcomes { get; init; } = [];

    /// <summary>
    /// The id of the machine the state spawns instead of running a train, or null. A spawn has no
    /// <see cref="Train"/>, no <see cref="Input"/> and no <see cref="Output"/>; its child's id goes into
    /// <see cref="ChildId"/>.
    /// </summary>
    internal string? Spawns { get; init; }

    /// <summary>The context field a spawned child's id goes into: the child's id in camel case, then <c>Id</c>.</summary>
    internal string? ChildId => Spawns is { } child ? ChildIdOf(child) : null;

    /// <summary>What the state does, as a problem names it: "invokes Shop.ITrain" or "spawns parcel".</summary>
    internal string Doing => Spawns is { } child ? $"spawns {child}" : $"invokes {Train}";

    /// <summary><c>parcel</c> → <c>parcelId</c>, <c>order-return</c> → <c>orderReturnId</c>.</summary>
    internal static string ChildIdOf(string machine)
    {
        var parts = machine.Split('-');
        return parts[0]
            + string.Concat(parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]))
            + "Id";
    }
}
