using System.Text.Json.Nodes;
using Trax.Core.Decisions;
using Trax.StateMachine;
using Trax.StateMachine.Features;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// What an answer comes to, as the host takes it: the option it names, unsure below its bar, and the outcome the
/// deciding state's rules then route it to.
/// </summary>
internal static class DecisionRouting
{
    private const string Done = "done";
    private const string Failed = "failed";

    /// <summary>
    /// The answer as a host's <c>Decide</c> settles it, or why it does not fit (<see cref="AnswerEntry.Unfit"/>). The
    /// checks are the ones Core makes on a data question's answer.
    /// </summary>
    internal static (RecordedChoice? Choice, string? Failed) Settle(
        DeclaredDecision decision,
        Answer answer
    ) =>
        (decision.Kind, answer) switch
        {
            (DeclaredDecision.ChoiceKind, ChoiceAnswer choice) => Choice(decision, choice),
            (DeclaredDecision.ScoreKind, ScoreAnswer score) => Score(decision, score),
            (DeclaredDecision.YesNoKind, YesNoAnswer yesNo) => YesNo(yesNo),
            _ => (null, AnswerEntry.Unfit),
        };

    private static (RecordedChoice?, string?) Choice(DeclaredDecision decision, ChoiceAnswer choice)
    {
        if (!Offers(decision, choice.Choice) || !Probability(choice.Confidence))
            return (null, AnswerEntry.Unfit);
        Dictionary<string, double>? probabilities = null;
        if (choice.Probabilities is { } given)
        {
            // Names the decision does not offer say nothing about its options, as Core ignores them.
            probabilities = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (name, p) in given.Where(g => Offers(decision, g.Key)))
            {
                if (!Probability(p))
                    return (null, AnswerEntry.Unfit);
                probabilities[name] = p;
            }
        }
        return (
            new RecordedChoice(choice.Choice, choice.Confidence, probabilities, Score: null),
            null
        );
    }

    private static (RecordedChoice?, string?) Score(DeclaredDecision decision, ScoreAnswer score)
    {
        var top = decision.Options.Count - 1;
        if (
            double.IsNaN(score.Score)
            || score.Score < 0
            || score.Score > top
            || !Probability(score.Confidence)
        )
            return (null, AnswerEntry.Unfit);
        Dictionary<string, double>? probabilities = null;
        if (score.Probabilities is { } given)
        {
            if (given.Count != decision.Options.Count || !given.All(Probability))
                return (null, AnswerEntry.Unfit);
            probabilities = decision
                .Options.Select((o, i) => KeyValuePair.Create(o.Name, given[i]))
                .ToDictionary(StringComparer.Ordinal);
        }
        return (
            new RecordedChoice(
                decision.Options[(int)Math.Floor(score.Score + 0.5)].Name,
                score.Confidence,
                probabilities,
                score.Score
            ),
            null
        );
    }

    private static (RecordedChoice?, string?) YesNo(YesNoAnswer yesNo)
    {
        var p = yesNo.Probability;
        if (!Probability(p))
            return (null, AnswerEntry.Unfit);
        var probabilities = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Yes"] = p,
            ["No"] = 1 - p,
        };
        return p >= 0.5
            ? (new RecordedChoice("Yes", p, probabilities, Score: null), null)
            : (new RecordedChoice("No", 1 - p, probabilities, Score: null), null);
    }

    private static bool Probability(double p) => !double.IsNaN(p) && p is >= 0 and <= 1;

    private static bool Offers(DeclaredDecision decision, string? name) =>
        decision.Options.Any(o => string.Equals(o.Name, name, StringComparison.Ordinal));

    /// <summary>The confidence an answer of <paramref name="choice"/> needs: its option's bar, else the decision's.</summary>
    internal static double Bar(DeclaredDecision decision, string choice) =>
        decision
            .Options.FirstOrDefault(o => string.Equals(o.Name, choice, StringComparison.Ordinal))
            ?.AtLeast
        ?? decision.AtLeast
        ?? 0;

    /// <summary>Whether the recorded answer falls below its bar, so the host takes it as unsure.</summary>
    internal static bool BelowBar(DeclaredDecision decision, RecordedChoice choice) =>
        choice.Confidence < Bar(decision, choice.Choice);

    /// <summary>
    /// The outcome an answer is routed to: <paramref name="choice"/> taken, or none (null) for an unsure answer. An
    /// unsure answer to a decision that refuses to guess fails, as the host's library train does.
    /// </summary>
    internal static string Route(DecisionExample example, string? choice)
    {
        var invoke = example.Invoke;
        if (choice is null && example.Decision.RefusesToGuess)
            return Phrase(invoke, Failed);
        var input = new JsonObject { [DeclaredDecision.Choice] = choice };
        foreach (
            var outcome in invoke.Outcomes.Values.Where(o =>
                string.Equals(o.Kind, Done, StringComparison.Ordinal)
            )
        )
            if (
                outcome.When is null
                || RuleEvaluator.Evaluate(
                    IrMachine.ReadRule(outcome.When),
                    example.Context,
                    input,
                    example.Machine.ExampleRules
                )
            )
                return outcome.Phrase;
        return Phrase(invoke, Failed);
    }

    /// <summary>Where a recorded entry routes, as the host takes it, bars applied.</summary>
    internal static string Route(DecisionExample example, AnswerEntry entry) =>
        entry.Answer is not { } answer ? Phrase(example.Invoke, Failed)
        : BelowBar(example.Decision, answer) ? Route(example, choice: null)
        : Route(example, answer.Choice);

    /// <summary>
    /// What the When expects, as the answers that would route there: each option taken with full confidence, and
    /// <c>unsure</c>.
    /// </summary>
    internal static string Expected(DecisionExample example)
    {
        var names = example
            .Decision.Options.Select(o => o.Name)
            .Where(n =>
                string.Equals(Route(example, n), example.Expected, StringComparison.Ordinal)
            )
            .ToList();
        if (string.Equals(Route(example, choice: null), example.Expected, StringComparison.Ordinal))
            names.Add("unsure");
        return names.Count == 0 ? "nothing" : string.Join(" or ", names);
    }

    private static string Phrase(GlossaryInvoke invoke, string kind) =>
        invoke
            .Outcomes.Values.First(o => string.Equals(o.Kind, kind, StringComparison.Ordinal))
            .Phrase;
}
