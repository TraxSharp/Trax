using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The input of <see cref="IDecideTrain"/>: which decision to ask, and the value it is asked about. The server builds
/// it when the deciding state is entered, from the host file and the instance's context; no client writes it.
/// </summary>
/// <param name="Machine">The machine whose state decides.</param>
/// <param name="State">The state that decides.</param>
/// <param name="Decision">The decision's name, as the lexicon declares it.</param>
/// <param name="About">
/// The value of the one context field the decision judges (its <c>About:</c>): the text of a string, the JSON of
/// anything else, or null when the field holds nothing. Nothing else of the context is carried.
/// </param>
public sealed record DecisionAsking(string Machine, string State, string Decision, string? About)
{
    /// <summary>
    /// The asking of <paramref name="decision"/> by <paramref name="machine"/> in <paramref name="state"/>, entered with
    /// <paramref name="context"/>: the judged field's value, the only part of the context the decider is given, a
    /// string as its text and anything else as its JSON. The one way both a lexicon's decision and a C# machine's
    /// <c>Decides</c> build it.
    /// </summary>
    internal static DecisionAsking Of(
        string machine,
        string state,
        DeclaredDecision decision,
        JsonObject context
    ) =>
        new(
            machine,
            state,
            decision.Name,
            context[decision.About] switch
            {
                null => null,
                JsonValue value when value.GetValueKind() == JsonValueKind.String =>
                    value.GetValue<string>(),
                var other => other.ToJsonString(),
            }
        );
}
