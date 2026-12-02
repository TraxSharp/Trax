using System.Globalization;
using Trax.Core.Decisions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// Measures decisions against the features' labelled cases: asks a live decider each one, reports how often its answer
/// routes where the When says, and checks a recorded set of answers against the features as they are now.
/// </summary>
internal static class DecisionEval
{
    /// <summary>Asks <paramref name="decider"/> every case, one at a time, as the host's library train would.</summary>
    /// <param name="model">The model to record when the decider does not name one on its answer.</param>
    internal static async Task<List<AnswerEntry>> AskAsync(
        IReadOnlyList<DecisionExample> examples,
        IDecider decider,
        string model,
        CancellationToken cancellationToken
    )
    {
        var entries = new List<AnswerEntry>(examples.Count);
        foreach (var example in examples)
        {
            var question = example.Question.ToQuestion();
            var result = await decider
                .Decide(
                    new DecisionRequest(
                        DeclaredDecision.Train,
                        new DecisionAbout(example.About),
                        [question]
                    ),
                    cancellationToken
                )
                .ConfigureAwait(false);
            var answer = result?.Answers?.GetValueOrDefault(question.Key);
            var (choice, failed) = answer is null
                ? ((RecordedChoice?)null, (string?)AnswerEntry.NoAnswer)
                : DecisionRouting.Settle(example.Decision, answer);
            entries.Add(
                new AnswerEntry(
                    example.Key,
                    example.Line,
                    Fingerprint(example),
                    example.Decision.Decider,
                    answer?.Model is { } named && !string.IsNullOrWhiteSpace(named) ? named : model,
                    AnswerKey.Sha256(example.About),
                    choice,
                    failed
                )
            );
        }
        return entries;
    }

    /// <summary>The decision's fingerprint as a host records it: its library train decides from a <see cref="DecisionAbout"/>.</summary>
    internal static string Fingerprint(DecisionExample example) =>
        example.Question.Fingerprint(typeof(DecisionAbout));

    /// <summary>
    /// Writes, per decision, how many cases the answers route where the features say, by the answer each expects; each
    /// miss with what it got; what each bar did; and whether the decision's <c>Eval: at least</c> floor is met.
    /// </summary>
    /// <returns>The decisions whose floor is not met, each as a line saying so.</returns>
    internal static async Task<List<string>> ReportAsync(
        IReadOnlyList<(DecisionExample Example, AnswerEntry Entry)> judged,
        IEnumerable<DeclaredDecision> decisions,
        TextWriter stdout
    )
    {
        var below = new List<string>();
        foreach (var decision in decisions.OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            var cases = judged
                .Where(j =>
                    string.Equals(j.Example.Decision.Name, decision.Name, StringComparison.Ordinal)
                )
                .ToList();
            var hits = cases.Count(Hit);
            var accuracy = Share(hits, cases.Count);
            var met =
                decision.EvalAtLeast is not { } floor || (cases.Count > 0 && accuracy >= floor);
            if (!met)
                below.Add(
                    Invariant(
                        $"{decision.Name}: {hits} of {cases.Count} recorded answers route as the features say ({accuracy:0.00}), below its Eval: at least {decision.EvalAtLeast}."
                    )
                );
            var lines = new List<string> { Summary(decision, hits, cases.Count, met) };
            lines.AddRange(Groups(cases));
            lines.AddRange(Bars(decision, cases));
            lines.AddRange(cases.Where(c => !Hit(c)).Select(Miss));
            foreach (var line in lines)
                await stdout.WriteLineAsync(line).ConfigureAwait(false);
        }
        return below;
    }

    private static string Summary(DeclaredDecision decision, int hits, int count, bool met)
    {
        var floor = decision.EvalAtLeast is { } at
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"; Eval: at least {at} is {(met ? "met" : "not met")}."
            )
            : ".";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{decision.Name}: {hits} of {count} routed as the features say ({Share(hits, count):0.00}){floor}"
        );
    }

    // Per answer the cases expect, how many routed there; then how many would have with no bar at all.
    private static IEnumerable<string> Groups(
        List<(DecisionExample Example, AnswerEntry Entry)> cases
    )
    {
        foreach (
            var group in cases
                .GroupBy(c => DecisionRouting.Expected(c.Example), StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
        )
            yield return Invariant($"  {group.Key}: {group.Count(Hit)} of {group.Count()}");
        var unbarred = cases.Count(c => HitWithoutBars(c.Example, c.Entry));
        yield return Invariant(
            $"  with no bars: {unbarred} of {cases.Count} ({Share(unbarred, cases.Count):0.00})"
        );
    }

    // What each bar did: the answers it held back as unsure, and whether that put them right or wrong.
    private static IEnumerable<string> Bars(
        DeclaredDecision decision,
        List<(DecisionExample Example, AnswerEntry Entry)> cases
    ) =>
        cases
            .Where(c => c.Entry.Answer is { } a && DecisionRouting.BelowBar(decision, a))
            .GroupBy(c => BarName(decision, c.Entry.Answer?.Choice ?? ""), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(bar =>
                Invariant(
                    $"  {bar.Key} held back {bar.Count()} answer(s) as unsure: {bar.Count(c => Hit(c) && !HitWithoutBars(c.Example, c.Entry))} would have gone wrong without it, {bar.Count(c => !Hit(c) && HitWithoutBars(c.Example, c.Entry))} would have gone right."
                )
            );

    private static string Miss((DecisionExample Example, AnswerEntry Entry) miss) =>
        $"  miss {miss.Example.Where} '{miss.Example.Key.Scenario}': expected '{miss.Example.Expected}' "
        + $"({DecisionRouting.Expected(miss.Example)}), got '{DecisionRouting.Route(miss.Example, miss.Entry)}' "
        + $"({Said(miss.Entry)})";

    private static double Share(int part, int whole) => whole == 0 ? 0 : (double)part / whole;

    /// <summary>
    /// What is stale in the answers files under <paramref name="featuresDir"/> for the cases the features hold now:
    /// a case with no answer (a scenario added), an answer with no case (a scenario gone), and an answer given to
    /// another question, decider, text or model. Empty when every answer stands.
    /// </summary>
    /// <param name="model">The model the answers must have come from; null to require only that each decision's agree.</param>
    internal static async Task<(
        List<string> Stale,
        List<(DecisionExample Example, AnswerEntry Entry)> Judged
    )> CheckAsync(string featuresDir, IReadOnlyList<DecisionExample> examples, string? model)
    {
        var stale = new List<string>();
        var recorded = await RecordedAsync(featuresDir, stale).ConfigureAwait(false);
        var judged = new List<(DecisionExample, AnswerEntry)>();
        foreach (var example in examples)
        {
            if (!recorded.Remove(example.Key, out var entry))
            {
                stale.Add(
                    $"{example.Where}: '{example.Key.Scenario}' reaches {example.Decision.Name} and no answer is recorded for it."
                );
                continue;
            }
            stale.AddRange(Stale(example, entry, model));
            judged.Add((example, entry));
        }
        foreach (var (key, _) in recorded.OrderBy(r => r.Key.ToString(), StringComparer.Ordinal))
            stale.Add(
                $"{AnswersFile.For(key.Feature)}: {key} is no longer a case the features hold: the scenario is gone, or no longer reaches the decision."
            );
        if (model is null)
            foreach (
                var decision in judged.GroupBy(j => j.Item1.Decision.Name, StringComparer.Ordinal)
            )
            {
                var models = decision
                    .Select(j => j.Item2.Model)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToList();
                if (models.Count > 1)
                    stale.Add(
                        $"{decision.Key}: its answers come from more than one model ({string.Join(", ", models)}). Run `trax machine eval` with one."
                    );
            }
        return (stale, judged);
    }

    // Every answer recorded under the features directory, by its case. An answers file with no feature beside it, and
    // a case recorded twice, are stale.
    private static async Task<Dictionary<AnswerKey, AnswerEntry>> RecordedAsync(
        string featuresDir,
        List<string> stale
    )
    {
        var recorded = new Dictionary<AnswerKey, AnswerEntry>();
        foreach (var file in AnswersFile.Under(featuresDir))
        {
            var feature = Path.ChangeExtension(file, ".feature");
            if (!File.Exists(Path.Combine(featuresDir, feature)))
            {
                stale.Add($"{file}: there is no {feature} beside it. Delete it.");
                continue;
            }
            foreach (
                var entry in await AnswersFile
                    .ReadAsync(Path.Combine(featuresDir, file), feature)
                    .ConfigureAwait(false)
            )
                if (!recorded.TryAdd(entry.Key, entry))
                    stale.Add($"{file}: {entry.Key} is recorded twice.");
        }
        return recorded;
    }

    // How a recorded answer no longer stands for its case: another question, decider, text or model.
    private static IEnumerable<string> Stale(
        DecisionExample example,
        AnswerEntry entry,
        string? model
    )
    {
        var file = AnswersFile.For(example.Key.Feature);
        if (!string.Equals(entry.Fingerprint, Fingerprint(example), StringComparison.Ordinal))
            yield return $"{file}: {example.Key} was answered for another question: {example.Decision.Name}'s words or options have changed.";
        if (!string.Equals(entry.Decider, example.Decision.Decider, StringComparison.Ordinal))
            yield return $"{file}: {example.Key} was answered by the decider '{entry.Decider}', and {example.Decision.Name} is decided by '{example.Decision.Decider}'.";
        if (!string.Equals(entry.Text, AnswerKey.Sha256(example.About), StringComparison.Ordinal))
            yield return $"{file}: {example.Key} was answered for other text: {example.Where} has changed what it sends.";
        if (model is not null && !string.Equals(entry.Model, model, StringComparison.Ordinal))
            yield return $"{file}: {example.Key} was answered by the model '{entry.Model}', not '{model}'.";
    }

    private static bool Hit((DecisionExample Example, AnswerEntry Entry) c) =>
        string.Equals(
            DecisionRouting.Route(c.Example, c.Entry),
            c.Example.Expected,
            StringComparison.Ordinal
        );

    private static bool HitWithoutBars(DecisionExample example, AnswerEntry entry) =>
        entry.Answer is { } a
            ? string.Equals(
                DecisionRouting.Route(example, a.Choice),
                example.Expected,
                StringComparison.Ordinal
            )
            : Hit((example, entry));

    // The bar an answer of this option is held to, and whose it is.
    private static string BarName(DeclaredDecision decision, string choice) =>
        decision
            .Options.FirstOrDefault(o => string.Equals(o.Name, choice, StringComparison.Ordinal))
            ?.AtLeast
            is { } own
            ? Invariant($"the bar {own} on {choice}")
            : Invariant($"the bar {decision.AtLeast ?? 0} on {decision.Name}");

    private static string Said(AnswerEntry entry) =>
        entry.Answer is { } a ? Invariant($"{a.Choice} at {a.Confidence:0.00}")
        : string.Equals(entry.Failed, AnswerEntry.NoAnswer, StringComparison.Ordinal) ? "no answer"
        : "an answer that does not fit";

    private static string Invariant(FormattableString text) =>
        text.ToString(CultureInfo.InvariantCulture);
}
