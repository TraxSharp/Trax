using System.Text.RegularExpressions;
using Trax.Core.Decisions;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Samples.SupportDesk.Api.Deciders;

/// <summary>
/// A stand-in for a model: answers the lexicon's three decisions from keywords in the text, so the sample runs with no
/// model and no network. It is a rule table, the way a team might start before a model is worth paying for, and it is
/// meant to be replaced: register a model's decider under <see cref="Key"/> instead and nothing else changes. Where no
/// keyword matches, or several disagree, it answers with low confidence, so the lexicon's bars send the ticket to a
/// person rather than guess.
/// </summary>
/// <remarks>
/// It reads only what the host hands a decider, the judged field (<see cref="DecisionAbout"/>), and never the rest of
/// the ticket. Its answers are measured against the features with <c>trax machine eval --decider</c>, and recorded in
/// the features' <c>.answers</c> files.
/// </remarks>
public sealed partial class KeywordTriage : IDecider
{
    /// <summary>The key the lexicon's decisions name in <c>Decided by:</c>, and the host registers this under.</summary>
    public const string Key = "support-model";

    /// <summary>The name its answers are recorded under, in place of a model's.</summary>
    public const string Model = "keyword-triage-1";

    private const double Sure = 0.9;
    private const double Torn = 0.6;
    private const double Guessing = 0.2;

    /// <inheritdoc />
    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.State is not DecisionAbout about)
            throw new ArgumentException(
                $"{nameof(KeywordTriage)} judges the text a deciding state hands it, and was handed a {request.State.GetType().Name}.",
                nameof(request)
            );

        var answers = new Dictionary<string, Answer>(StringComparer.Ordinal);
        foreach (var question in request.Questions)
        {
            Answer answer = (question.Key, question) switch
            {
                ("ticket-route", ChoiceQuestion route) => Route(route, about.About),
                ("upset", YesNoQuestion) => Upset(about.About),
                ("severity", ScoreQuestion severity) => Severity(severity, about.About),
                _ => throw new InvalidOperationException(
                    $"{nameof(KeywordTriage)} has no rule for the question '{question.Key}'."
                ),
            };
            answers[question.Key] = answer with { Model = Model };
        }
        return Task.FromResult(new DecisionResult(answers));
    }

    // Which team: one kind of keyword is sure, several are torn (an outage wins, then a refund), none is a guess.
    private static ChoiceAnswer Route(ChoiceQuestion question, string text)
    {
        var found = new List<string>();
        if (EscalateWords.IsMatch(text))
            found.Add("Escalate");
        if (RefundWords.IsMatch(text))
            found.Add("Refund");
        if (SelfServeWords.IsMatch(text))
            found.Add("SelfServe");
        return found.Count switch
        {
            0 => new ChoiceAnswer(Offered(question, "SelfServe"), Guessing),
            1 => new ChoiceAnswer(Offered(question, found[0]), Sure),
            _ => new ChoiceAnswer(Offered(question, found[0]), Torn),
        };
    }

    // Upset or not: a complaint about waiting, writing again or leaving says yes.
    private static YesNoAnswer Upset(string text) =>
        new(UpsetWords.IsMatch(text) ? Sure : 1 - Sure);

    // How bad: a level from the worst words found, or a guess at the lowest when there are none.
    private static ScoreAnswer Severity(ScoreQuestion question, string text)
    {
        if (question.Levels.Count != 3)
            throw new InvalidOperationException(
                $"{nameof(KeywordTriage)} scores severity on three levels, and the question has {question.Levels.Count}."
            );
        return CriticalWords.IsMatch(text) ? new ScoreAnswer(2, Sure)
            : MajorWords.IsMatch(text) ? new ScoreAnswer(1, Sure)
            : MinorWords.IsMatch(text) ? new ScoreAnswer(0, Sure)
            : new ScoreAnswer(0, Guessing);
    }

    // The option by its name, refusing one the question does not offer, so a renamed option in the lexicon fails here.
    private static string Offered(ChoiceQuestion question, string name) =>
        question.Options.Any(o => string.Equals(o.Name, name, StringComparison.Ordinal))
            ? name
            : throw new InvalidOperationException(
                $"The question '{question.Key}' offers no option '{name}', which {nameof(KeywordTriage)} answers with."
            );

    private const RegexOptions Words =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    [GeneratedRegex(
        @"\b(down|outage|hacked|breach|stolen|lawyer|legal|data loss|logged in to my account|changed my password)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex EscalateWords { get; }

    [GeneratedRegex(
        @"\b(refund|money back|charged twice|chargeback)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex RefundWords { get; }

    [GeneratedRegex(
        @"\b(how do i|how to|where do i|where can i|can i)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SelfServeWords { get; }

    [GeneratedRegex(
        @"\b(third time|nobody has answered|cancelling|cancel my subscription|unacceptable|ridiculous|furious|worst)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex UpsetWords { get; }

    [GeneratedRegex(
        @"\b(nobody|everyone|every|lost|never charged|cannot place orders|security)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CriticalWords { get; }

    [GeneratedRegex(
        @"\b(several|two of us|our team|no way around)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex MajorWords { get; }

    [GeneratedRegex(
        @"\b(for now|workaround|if we wait|only me)\b",
        Words,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex MinorWords { get; }
}
