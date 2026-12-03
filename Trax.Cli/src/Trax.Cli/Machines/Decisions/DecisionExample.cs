using System.Text.Json.Nodes;
using Trax.Core.Decisions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// One time a scenario reaches a decision and its When names the outcome it expects: the labelled case an eval asks a
/// live decider about. A When that names the decision's failed or called-off outcome is not one; it says nothing about
/// judgment.
/// </summary>
/// <param name="Key">What identifies it in the answers file.</param>
/// <param name="Decision">The decision as the lexicon declares it.</param>
/// <param name="Question">The decision as the host asks it.</param>
/// <param name="Machine">The machine that decides it.</param>
/// <param name="Invoke">The deciding state's invoke, whose outcomes route the answer.</param>
/// <param name="Line">The line of the When that names the outcome, or of the row for an outline's row.</param>
/// <param name="Expected">The outcome the When names.</param>
/// <param name="About">The judged field's value, the only thing the decider is shown besides the question.</param>
/// <param name="Context">The instance's context when it decides, which the outcomes' rules read.</param>
internal sealed record DecisionExample(
    AnswerKey Key,
    DeclaredDecision Decision,
    DataQuestion Question,
    GlossaryMachine Machine,
    GlossaryInvoke Invoke,
    long Line,
    string Expected,
    string About,
    JsonObject Context
)
{
    /// <summary>Where it is, as file:line, for a report.</summary>
    internal string Where =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Key.Feature}:{Line}");
}
