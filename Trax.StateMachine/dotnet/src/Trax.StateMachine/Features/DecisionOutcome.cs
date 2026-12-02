using System.Text.Json.Nodes;

namespace Trax.StateMachine.Features;

/// <summary>
/// One outcome of a state that decides, as the glossary writes it: <c>done</c> with the <see cref="Answers"/> it takes
/// and the context rule it also needs (<see cref="When"/>), <c>unsure</c>, <c>failed</c> or <c>cancelled</c>.
/// </summary>
internal sealed record DecisionOutcome(
    string Phrase,
    string Kind,
    IReadOnlyList<string> Answers,
    JsonObject? When
);
