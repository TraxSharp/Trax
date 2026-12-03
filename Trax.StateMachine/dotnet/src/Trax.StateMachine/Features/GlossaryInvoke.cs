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
}
