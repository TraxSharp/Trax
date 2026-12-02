using Trax.StateMachine.Features;

namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// The default <see cref="IFeatureAnswers"/>: the answer the When's outcome takes, as sure as can be, so the host routes
/// it as an in-memory run does. An unsure outcome is an answer below its bar, and the failed one is no answer at all.
/// </summary>
internal sealed class ScriptedFeatureAnswers(Glossary glossary) : IFeatureAnswers
{
    public ValueTask<Trax.Core.Decisions.Answer?> Answer(
        FeatureAsking asking,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(asking);
        var decision = glossary.Decisions[asking.Decision];
        if (asking.Failed)
            return ValueTask.FromResult<Trax.Core.Decisions.Answer?>(null);
        return ValueTask.FromResult<Trax.Core.Decisions.Answer?>(
            asking.Choice is { } choice ? Sure(decision, choice) : Unsure(decision, asking)
        );
    }

    private static Trax.Core.Decisions.Answer Sure(DeclaredDecision decision, string choice) =>
        decision.Kind switch
        {
            DeclaredDecision.YesNoKind => new Trax.Core.Decisions.YesNoAnswer(
                string.Equals(choice, "Yes", StringComparison.Ordinal) ? 1 : 0
            ),
            DeclaredDecision.ScoreKind => new Trax.Core.Decisions.ScoreAnswer(
                Level(decision, choice),
                1
            ),
            _ => new Trax.Core.Decisions.ChoiceAnswer(choice, 1),
        };

    // An answer whose confidence is under its bar. A decision whose bars leave no such answer cannot be unsure on a
    // host, whatever its decider says, so the step fails rather than route an answer the host would not give.
    private static Trax.Core.Decisions.Answer Unsure(
        DeclaredDecision decision,
        FeatureAsking asking
    )
    {
        switch (decision.Kind)
        {
            case DeclaredDecision.YesNoKind:
                // A probability of one half is Yes at 0.5, the least sure a yes/no answer can be.
                if (Bar(decision, "Yes") > 0.5)
                    return new Trax.Core.Decisions.YesNoAnswer(0.5);
                break;
            case DeclaredDecision.ScoreKind:
                for (var i = 0; i < decision.Options.Count; i++)
                    if (Bar(decision, decision.Options[i].Name) > 0)
                        return new Trax.Core.Decisions.ScoreAnswer(i, 0);
                break;
            default:
                foreach (var option in decision.Options)
                    if (Bar(decision, option.Name) > 0)
                        return new Trax.Core.Decisions.ChoiceAnswer(option.Name, 0);
                break;
        }
        throw new InvalidOperationException(
            $"'{asking.Outcome}' is the unsure outcome of the decision '{decision.Name}', and no answer to it is "
                + "under its bar, so a host never takes it. Give the decision a bar ('At least:') or run the scenario "
                + "in memory."
        );
    }

    // The confidence an answer needs, as Trax.Core reads it: the option's own bar, else the decision's.
    private static double Bar(DeclaredDecision decision, string answer) =>
        decision
            .Options.FirstOrDefault(o => string.Equals(o.Name, answer, StringComparison.Ordinal))
            ?.AtLeast
        ?? decision.AtLeast
        ?? 0;

    private static int Level(DeclaredDecision decision, string level)
    {
        for (var i = 0; i < decision.Options.Count; i++)
            if (string.Equals(decision.Options[i].Name, level, StringComparison.Ordinal))
                return i;
        throw new InvalidOperationException(
            $"'{level}' is not a level of the decision '{decision.Name}'."
        );
    }
}
