using System.Globalization;
using Trax.Core.Extensions;

namespace Trax.Core.Decisions;

/// <summary>
/// A <see cref="DataQuestion"/> as a <c>Decide</c> asks it: the same checks on the answer as the
/// typed questions make, with the options looked up by name instead of parsed as enum members.
/// </summary>
internal sealed class DataSpec(DataQuestion question) : QuestionSpec
{
    /// <summary>The names a yes/no question's two options take.</summary>
    internal const string Yes = "Yes",
        No = "No";

    public override string Key => question.Key;

    public override Type On => typeof(DataDecision);

    public override Type DecisionType => typeof(DataDecision);

    public override string? Problem =>
        question.Problems() is { Count: > 0 } problems ? string.Join(' ', problems) : null;

    public override Question ToQuestion() => question.ToQuestion();

    public override object ToDecision(Answer answer) =>
        question.Kind switch
        {
            DataQuestionKind.Choice => Choice(answer),
            DataQuestionKind.Score => Score(answer),
            _ => YesNo(answer),
        };

    private DataDecision Choice(Answer answer)
    {
        if (answer is not ChoiceAnswer choice)
            throw new InvalidAnswerException(
                $"answered '{Key}' with a {answer.GetType().Name}, not a choice",
                "its recorded answer is not a choice"
            );

        if (question.Option(choice.Choice ?? "") is null)
            throw new InvalidAnswerException(
                $"answered '{Key}' with '{choice.Choice}', which is not one of its options",
                "its recorded answer is not one of its options"
            );

        CheckProbability(choice.Confidence, "a confidence of");

        Dictionary<string, double>? probabilities = null;

        if (choice.Probabilities is { } given)
        {
            probabilities = new Dictionary<string, double>(StringComparer.Ordinal);

            // Names the question did not offer are ignored: they say nothing about these options.
            foreach (var (name, p) in given)
                if (question.Option(name) is not null)
                {
                    CheckProbability(p, $"a probability for '{name}' of");
                    probabilities[name] = p;
                }
        }

        return Decided(choice.Choice.NotNull(), choice.Confidence, probabilities, choice.Model);
    }

    private DataDecision Score(Answer answer)
    {
        if (answer is not ScoreAnswer score)
            throw new InvalidAnswerException(
                $"answered '{Key}' with a {answer.GetType().Name}, not a score",
                "its recorded answer is not a score"
            );

        var levels = question.Options;
        var top = levels.Count - 1;

        if (double.IsNaN(score.Score) || score.Score < 0 || score.Score > top)
            throw new InvalidAnswerException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"scored '{Key}' at {Format(score.Score)}, outside its levels 0 to {top}"
                ),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"its recorded score is outside its levels 0 to {top}"
                )
            );

        CheckProbability(score.Confidence, "a confidence of");

        Dictionary<string, double>? probabilities = null;

        if (score.Probabilities is { } given)
        {
            if (given.Count != levels.Count)
                throw new InvalidAnswerException(
                    $"gave {given.Count} probabilities for '{Key}', which has {levels.Count} levels",
                    $"its recorded answer does not give one probability for each of its {levels.Count} levels"
                );

            probabilities = new Dictionary<string, double>(StringComparer.Ordinal);

            for (var i = 0; i < given.Count; i++)
            {
                CheckProbability(given[i], $"a probability for '{levels[i].Name}' of");
                probabilities[levels[i].Name] = given[i];
            }
        }

        var nearest = levels[(int)Math.Floor(score.Score + 0.5)].Name;

        return Decided(nearest, score.Confidence, probabilities, score.Model) with
        {
            Score = score.Score,
        };
    }

    private DataDecision YesNo(Answer answer)
    {
        if (answer is not YesNoAnswer yesNo)
            throw new InvalidAnswerException(
                $"answered '{Key}' with a {answer.GetType().Name}, not a yes/no",
                "its recorded answer is not a yes/no"
            );

        var p = yesNo.Probability;

        CheckProbability(p, "a probability of");

        var probabilities = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [Yes] = p,
            [No] = 1 - p,
        };

        return p >= 0.5
            ? Decided(Yes, p, probabilities, yesNo.Model)
            : Decided(No, 1 - p, probabilities, yesNo.Model);
    }

    /// <summary>The decision, marked unsure when the confidence is below its option's bar.</summary>
    private DataDecision Decided(
        string choice,
        double confidence,
        IReadOnlyDictionary<string, double>? probabilities,
        string? model
    ) =>
        new(
            Key,
            choice,
            confidence,
            Unsure: confidence < question.BarFor(choice),
            probabilities,
            model
        );

    /// <summary>
    /// A data question is asked only by a <c>Decide</c>, which knows nothing of what is done with
    /// the decision after it, so two answers agree when they come to the same option with the
    /// same certainty: both sure, or both unsure.
    /// </summary>
    protected override bool SameAnswer(object live, object shadow) =>
        live is DataDecision a
        && shadow is DataDecision b
        && string.Equals(a.Choice, b.Choice, StringComparison.Ordinal)
        && a.Unsure == b.Unsure;
}
