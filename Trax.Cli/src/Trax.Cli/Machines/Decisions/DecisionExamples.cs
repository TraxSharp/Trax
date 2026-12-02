using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// Every labelled case the features hold for their decisions, found by deriving the machines and playing each scenario
/// on them in memory, as derivation's own check does: each time a When names an outcome of a decision the machine
/// waits on, the instance's judged field then and the outcome named.
/// </summary>
internal static class DecisionExamples
{
    private const string Done = "done";
    private const string Unsure = "unsure";

    /// <summary>The cases, in file and line order, or the problems that stopped them being read.</summary>
    internal static async Task<(
        IReadOnlyList<DecisionExample> Examples,
        IReadOnlyList<string> Problems
    )> ReadAsync(Glossary glossary, IReadOnlyList<(string Path, string Text)> features)
    {
        var derived = await FeatureDerivation.DeriveAsync(glossary, features).ConfigureAwait(false);
        if (derived.Problems.Count > 0 || derived.Host is null)
            return (
                [],
                [
                    .. derived.Problems.Select(p => p.ToString()),
                    $"{derived.Problems.Count} problem(s) deriving the machines: run `trax machine from-gherkin` and fix them first.",
                ]
            );
        var irs = derived.Irs.ToDictionary(
            kv => kv.Key,
            kv => JsonNode.Parse(kv.Value).NotNull().AsObject(),
            StringComparer.Ordinal
        );
        var host = HostFile.Read(derived.Host);
        if (DecisionCatalog.Of(host) is not { } catalog)
            return ([], []);

        var (scenarios, _) = FeatureFiles.Parse(features);
        var resolver = new StepResolver(glossary);
        var found = new Found(glossary, catalog);
        foreach (
            var scenario in scenarios
                .Where(s => !s.HostOnly)
                .OrderBy(s => s.File, StringComparer.Ordinal)
                .ThenBy(s => s.Line)
        )
        {
            var walk = Walk.Run(scenario, glossary, resolver);
            var driver = new ExampleDriver(new MemoryDriver(irs, host, glossary));
            var run = await ScenarioRunner.Run(walk, glossary, driver).ConfigureAwait(false);
            if (run.Failure is { } failure)
                found.Problems.Add(
                    $"{scenario.Id}: the derived machine answers this differently: {failure.Message}"
                );
            else
                found.Add(scenario, walk, driver.Told);
        }
        return (found.Examples, found.Problems);
    }

    // The cases found so far, and the problems.
    private sealed class Found(Glossary glossary, DecisionCatalog catalog)
    {
        private readonly Dictionary<AnswerKey, long> _seen = [];

        internal List<DecisionExample> Examples { get; } = [];
        internal List<string> Problems { get; } = [];

        // The cases of one scenario that ran. The session tells the driver an outcome only from a When that names one,
        // in step order, so the i-th told is the i-th such When.
        internal void Add(
            FeatureScenario scenario,
            Walk walk,
            List<(InstanceKey Key, string State, string Phrase, JsonObject Context)> told
        )
        {
            var whens = scenario
                .Steps.Where(s =>
                    walk.Steps.Exists(w => w.Step == s && w.Meaning is Meaning.Outcome)
                )
                .ToList();
            var asked = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < told.Count && i < whens.Count; i++)
            {
                var (key, state, phrase, context) = told[i];
                var machine = glossary.Machines[key.Machine];
                var invoke = machine.Invokes[state];
                if (invoke.Decision is not { } decision)
                    continue;
                var occurrence = asked[decision.Name] = asked.GetValueOrDefault(decision.Name) + 1;
                var kind = invoke
                    .DecisionOutcomes.First(o =>
                        string.Equals(o.Phrase, phrase, StringComparison.Ordinal)
                    )
                    .Kind;
                if (kind is not (Done or Unsure))
                    continue;
                // An outline's steps share their lines across its rows, so a row's case is found at the row.
                var line = scenario.Row is null ? whens[i].Line : scenario.Line;
                var answerKey = new AnswerKey(
                    decision.Name,
                    scenario.File,
                    scenario.Title ?? scenario.Name,
                    scenario.Row is { } row ? AnswerKey.RowHash(row) : null,
                    occurrence
                );
                if (Judged(answerKey, line, decision, context) is { } about)
                    Examples.Add(
                        new DecisionExample(
                            answerKey,
                            decision,
                            catalog.Question(decision),
                            machine,
                            invoke,
                            line,
                            phrase,
                            about,
                            context
                        )
                    );
            }
        }

        // The judged text, or null once the case is refused: the same key as an earlier case, or nothing to judge.
        private string? Judged(
            AnswerKey key,
            long line,
            DeclaredDecision decision,
            JsonObject context
        )
        {
            if (_seen.TryGetValue(key, out var first))
            {
                Problems.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{key.Feature}:{line}: '{key.Scenario}' is the same scenario as the one at line {first}, so an answer recorded for one would be read for both. Rename one, or remove the repeated row."
                    )
                );
                return null;
            }
            _seen[key] = line;
            var about = About(context, decision.About);
            if (about is null)
                Problems.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{key.Feature}:{line}: the decision '{decision.Name}' judges {decision.About}, which holds nothing here, so there is nothing to ask about."
                    )
                );
            return about;
        }
    }

    // The judged field as the host passes it: a string as it is, anything else as its JSON, nothing as null.
    private static string? About(JsonObject context, string field) =>
        context[field] switch
        {
            null => null,
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            var other => other.ToJsonString(),
        };
}
