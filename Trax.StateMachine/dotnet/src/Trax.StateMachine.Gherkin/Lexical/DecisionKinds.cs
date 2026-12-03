namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>The kinds of decision a lexicon declares, as the glossary writes them.</summary>
internal static class DecisionKinds
{
    internal const string Choice = Trax.StateMachine.Features.DeclaredDecision.ChoiceKind;
    internal const string YesNo = Trax.StateMachine.Features.DeclaredDecision.YesNoKind;
    internal const string Score = Trax.StateMachine.Features.DeclaredDecision.ScoreKind;
}
