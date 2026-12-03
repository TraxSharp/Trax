namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>
/// An <c>Outcome:</c> under <c>Decides:</c>: <c>done</c> with the answers it takes and the context rule it also needs,
/// <c>unsure</c>, <c>failed</c> or <c>cancelled</c>.
/// </summary>
internal sealed record LxDecisionOutcome(
    string Phrase,
    string Kind,
    IReadOnlyList<string> Answers,
    LxRule? When,
    int Line
);
