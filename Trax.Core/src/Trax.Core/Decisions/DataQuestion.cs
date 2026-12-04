namespace Trax.Core.Decisions;

/// <summary>
/// A question whose options are data rather than the members of an enum, for a decision declared
/// outside C#, such as one read from a file when the host starts. A <c>Decide</c> asks it with
/// <see cref="Questions{TState}.Ask(DataQuestion)"/>, or builds it from the state when it runs with
/// <see cref="Questions{TState}.Ask(Func{TState, DataQuestion})"/>, and puts a
/// <see cref="DataDecision"/> in Memory.
/// </summary>
/// <remarks>
/// It is asked exactly as a typed question is: the same validation of the answer, the same
/// <see cref="IDecisionObserver"/> reports (a <see cref="DecisionMade"/>, or a
/// <see cref="DecisionRefused"/> for an answer that does not fit), the same
/// <see cref="IDecisionReplay"/> checks, and the same shadows. The decider is handed the same
/// <see cref="ChoiceQuestion"/>, <see cref="YesNoQuestion"/> or <see cref="ScoreQuestion"/> a typed
/// question with the same key, words and options would be, so a typed and a data question that
/// say the same thing have the same <see cref="Fingerprint"/>. The decisions the observer is told
/// of carry <see cref="DataDecision"/> as their <see cref="DecisionMade.QuestionType"/>.
///
/// <para>An answer that names no option, a confidence or probability outside 0 to 1, or a score off
/// the levels is refused and fails the run, as it does for a typed question. An answer that fits
/// but falls below its option's bar is a decision marked <see cref="DataDecision.Unsure"/>.</para>
/// </remarks>
/// <param name="Kind">What kind of answer it asks for.</param>
/// <param name="Key">
/// The key it is asked under (see <see cref="QuestionKey"/>): 1 to
/// <see cref="QuestionKey.MaxLength"/> ASCII letters, digits, <c>_</c>, <c>-</c> or <c>.</c>.
/// </param>
/// <param name="Asking">What is being asked, in words. A model sees only this and the options.</param>
/// <param name="Options">
/// The options of a choice; the levels of a score, lowest first, at least two; or, for a yes/no
/// question, up to one each named <c>Yes</c> and <c>No</c>, to say what each means and set its bar.
/// </param>
/// <seealso href="https://traxsharp.net/docs/core/decisions">Decisions</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/train-methods/data-question">SDK reference</seealso>
public sealed record DataQuestion(
    DataQuestionKind Kind,
    string Key,
    string Asking,
    IReadOnlyList<DataOption> Options
)
{
    /// <summary>
    /// The confidence, from 0 to 1, below which an answer is marked
    /// <see cref="DataDecision.Unsure"/>, for every option that does not set its own. Defaults to 0.
    /// </summary>
    public double RequireConfidence { get; init; }

    /// <summary>
    /// The key of the decider that answers it, registered in the container as a keyed
    /// <see cref="IDecider"/> (<c>AddKeyedSingleton&lt;IDecider, T&gt;(key)</c>), or null for the
    /// registered <see cref="IDecider"/>. A key that nothing is registered under fails the run.
    /// Not part of the <see cref="Fingerprint"/>, and neither are the bars.
    /// </summary>
    public string? DecidedBy { get; init; }

    /// <summary>
    /// What is wrong with the declaration, each phrased for whoever has to fix it; empty when it
    /// can be asked. A <c>Decide</c> refuses a question with any.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();

        if (!Enum.IsDefined(Kind))
            problems.Add($"asks a question of kind '{Kind}', which is not a kind Trax asks.");

        if (!QuestionKey.IsValid(Key))
            problems.Add(
                $"asks under the question key '{Key}'. A key is 1 to {QuestionKey.MaxLength} "
                    + "ASCII letters, digits, '_', '-' or '.'."
            );

        if (string.IsNullOrWhiteSpace(Asking))
            problems.Add(
                $"asks nothing under the question key '{Key}'. A model sees only the question "
                    + "and its options, so say what is being judged."
            );

        if (DecidedBy is { } decider && !QuestionKey.IsValid(decider))
            problems.Add(
                $"names the decider key '{decider}'. A decider key is 1 to "
                    + $"{QuestionKey.MaxLength} ASCII letters, digits, '_', '-' or '.'."
            );

        if (BarProblem(RequireConfidence) is { } bar)
            problems.Add($"{bar} for '{Key}', {Probability}");

        problems.AddRange(OptionProblems());

        return problems;
    }

    /// <summary>What is wrong with the options, each one and how many there are.</summary>
    private List<string> OptionProblems()
    {
        var problems = new List<string>();
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

        foreach (var option in Options ?? [])
        {
            if (option is null)
            {
                problems.Add($"offers an option under '{Key}' that is null.");
                continue;
            }

            if (!QuestionKey.IsValid(option.Name))
                problems.Add(
                    $"offers an option named '{option.Name}' under '{Key}'. An option's name is 1 "
                        + $"to {QuestionKey.MaxLength} ASCII letters, digits, '_', '-' or '.'."
                );
            else if (!seen.Add(option.Name))
                problems.Add(
                    $"offers the option '{option.Name}' twice under '{Key}'. Offer each option once."
                );

            if (BarProblem(option.RequireConfidence) is { } optionBar)
                problems.Add($"{optionBar} for '{option.Name}' under '{Key}', {Probability}");

            if (Kind == DataQuestionKind.YesNo && option.Name is not (DataSpec.Yes or DataSpec.No))
                problems.Add(
                    $"offers '{option.Name}' on the yes/no question '{Key}', whose options can "
                        + "only be Yes and No."
                );
        }

        var count = Options?.Count ?? 0;

        if (Kind == DataQuestionKind.Choice && count == 0)
            problems.Add($"offers no options under '{Key}'. Offer at least one.");

        if (Kind == DataQuestionKind.Score && count < 2)
            problems.Add(
                $"rates '{Key}' on fewer than two levels, so no score can be placed on it."
            );

        return problems;
    }

    /// <summary>
    /// The question as its decider is asked it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The declaration has <see cref="Problems"/>.</exception>
    public Question ToQuestion()
    {
        if (Problems() is { Count: > 0 } problems)
            throw new InvalidOperationException(
                $"The question '{Key}' cannot be asked: it {string.Join(' ', problems)}"
            );

        var criteria = (Options ?? []).Select(o => new Criterion(o.Name, o.Description)).ToList();

        return Kind switch
        {
            DataQuestionKind.Choice => new ChoiceQuestion(Key, Asking, criteria),
            DataQuestionKind.Score => new ScoreQuestion(Key, Asking, criteria),
            _ => new YesNoQuestion(
                Key,
                Asking,
                Option(DataSpec.Yes)?.Description,
                Option(DataSpec.No)?.Description
            ),
        };
    }

    /// <summary>
    /// The <see cref="DecisionMade.Fingerprint"/> a <c>Decide</c> about <paramref name="state"/>
    /// records when it asks this question, computed without running anything, so a tool can tell
    /// whether an answer recorded by a host was given to this declaration.
    /// </summary>
    /// <remarks>
    /// It covers the step, the state's type (by its <see cref="QuestionKey"/>), the kind, the key,
    /// the words, and each option's name and description, in order. It does not cover the bars,
    /// <see cref="DecidedBy"/>, the state's value or the model. A typed question with the same key,
    /// words and options has the same fingerprint.
    /// </remarks>
    /// <param name="state">The type the <c>Decide</c> decides from, its <c>TState</c>.</param>
    /// <exception cref="InvalidOperationException">The declaration has <see cref="Problems"/>.</exception>
    public string Fingerprint(Type state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return QuestionFingerprint.Of(QuestionFingerprint.DecideStep(state), state, ToQuestion());
    }

    /// <summary>The option named <paramref name="name"/>, or null.</summary>
    internal DataOption? Option(string name) =>
        (Options ?? []).FirstOrDefault(o => string.Equals(o?.Name, name, StringComparison.Ordinal));

    /// <summary>The bar an answer of <paramref name="name"/> has to reach.</summary>
    internal double BarFor(string name) => Option(name)?.RequireConfidence ?? RequireConfidence;

    private const string Probability = "which is not between 0 and 1. Confidence is a probability.";

    private static string? BarProblem(double? bar) =>
        bar is { } v && (double.IsNaN(v) || v is < 0 or > 1)
            ? $"requires a confidence of {QuestionSpec.Format(v)}"
            : null;
}
