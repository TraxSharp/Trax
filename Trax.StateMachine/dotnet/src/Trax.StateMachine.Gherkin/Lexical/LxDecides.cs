namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>A <c>Decides:</c> block: the decision a state makes, and where each of its answers goes.</summary>
internal sealed class LxDecides(string decision, string state, int line)
{
    internal string Decision { get; } = decision;
    internal string State { get; } = state;
    internal int Line { get; } = line;
    internal List<LxDecisionOutcome> Outcomes { get; } = [];
}
