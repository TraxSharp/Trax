using Gherkin;
using Gherkin.CucumberMessages;
using Gherkin.CucumberMessages.Pickles;
using Io.Cucumber.Messages.Types;

namespace Trax.StateMachine.Gherkin;

/// <summary>
/// Reads feature files with Cucumber's own parser (ADR 0058) into scenarios: Backgrounds, Rules, outlines and
/// And/But are resolved by the parser. What derivation does not read is refused rather than skipped: a data table, a
/// DocString, and a <c>*</c> step, which has no Given, When or Then meaning.
/// </summary>
internal static class FeatureFiles
{
    internal static (List<FeatureScenario> Scenarios, List<Problem> Problems) Parse(
        IEnumerable<(string Path, string Text)> files
    )
    {
        var scenarios = new List<FeatureScenario>();
        var problems = new List<Problem>();
        foreach (var (path, text) in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            global::Gherkin.Ast.GherkinDocument ast;
            try
            {
                ast = new Parser().Parse(new StringReader(text));
            }
            catch (CompositeParserException ex)
            {
                problems.AddRange(
                    ex.Errors.Select(e => new Problem(path, e.Location?.Line ?? 0, e.Message))
                );
                continue;
            }
            catch (ParserException ex)
            {
                problems.Add(new Problem(path, ex.Location?.Line ?? 0, ex.Message));
                continue;
            }
            if (ast.Feature is null)
                continue;

            var ids = new IncrementingIdGenerator();
            var document = new AstMessagesConverter(ids).ConvertGherkinDocumentToEventArgs(
                ast,
                path
            );
            var lines = Lines(document);
            var (titles, rows) = Names(document);
            foreach (var pickle in new PickleCompiler(ids).Compile(document))
            {
                var steps = ReadSteps(path, pickle, lines, problems);
                // A pickle's line is its example row's for an outline and its scenario's otherwise. Read from
                // the ids, since the Cucumber.Messages major Reqnroll is built against has no Pickle.Location.
                var scenarioLine = lines.GetValueOrDefault(pickle.AstNodeIds[0]);
                scenarios.Add(
                    new FeatureScenario(
                        path,
                        lines.GetValueOrDefault(pickle.AstNodeIds[^1], scenarioLine),
                        pickle.Name,
                        pickle.AstNodeIds.Count > 1 ? scenarioLine : null,
                        steps,
                        pickle.Tags.Select(t => t.Name).ToList()
                    )
                    {
                        Title = titles.GetValueOrDefault(pickle.AstNodeIds[0]),
                        Row =
                            pickle.AstNodeIds.Count > 1
                                ? rows.GetValueOrDefault(pickle.AstNodeIds[^1])
                                : null,
                    }
                );
            }
        }
        return (scenarios, problems);
    }

    // A pickle's steps, refusing what derivation does not read.
    private static List<FeatureStep> ReadSteps(
        string path,
        Pickle pickle,
        Dictionary<string, long> lines,
        List<Problem> problems
    )
    {
        var steps = new List<FeatureStep>();
        foreach (var step in pickle.Steps)
        {
            var line = lines.GetValueOrDefault(step.AstNodeIds[0]);
            if (step.Argument?.DataTable is not null)
                problems.Add(
                    new Problem(path, line, "A data table is not read. Write one step per value.")
                );
            if (step.Argument?.DocString is not null)
                problems.Add(
                    new Problem(
                        path,
                        line,
                        "A DocString is not read. Put the value in quotes in the step."
                    )
                );
            if (step.Type is PickleStepType.UNKNOWN)
            {
                problems.Add(
                    new Problem(
                        path,
                        line,
                        $"'* {step.Text}' has no Given, When or Then meaning. Write it with one of them."
                    )
                );
                continue;
            }
            steps.Add(
                new FeatureStep(
                    step.Type switch
                    {
                        PickleStepType.CONTEXT => StepKind.Given,
                        PickleStepType.ACTION => StepKind.When,
                        _ => StepKind.Then,
                    },
                    step.Text,
                    line
                )
            );
        }
        return steps;
    }

    // The line of every scenario, step and example row, by its id.
    private static Dictionary<string, long> Lines(GherkinDocument document)
    {
        var lines = new Dictionary<string, long>(StringComparer.Ordinal);
        void Steps(IEnumerable<Step> steps)
        {
            foreach (var step in steps)
                lines[step.Id] = step.Location.Line;
        }
        void Scenario(Scenario scenario)
        {
            lines[scenario.Id] = scenario.Location.Line;
            Steps(scenario.Steps);
            foreach (var examples in scenario.Examples)
            foreach (var row in examples.TableBody)
                lines[row.Id] = row.Location.Line;
        }
        foreach (var child in document.Feature.Children)
        {
            if (child.Background is { } background)
                Steps(background.Steps);
            if (child.Scenario is { } scenario)
                Scenario(scenario);
            if (child.Rule is { } rule)
                foreach (var ruleChild in rule.Children)
                {
                    if (ruleChild.Background is { } ruleBackground)
                        Steps(ruleBackground.Steps);
                    if (ruleChild.Scenario is { } ruleScenario)
                        Scenario(ruleScenario);
                }
        }
        return lines;
    }

    // Every scenario's name as written, and every example row's values by column, by id.
    private static (
        Dictionary<string, string> Titles,
        Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>> Rows
    ) Names(GherkinDocument document)
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = new Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>>(
            StringComparer.Ordinal
        );
        void Scenario(Scenario scenario)
        {
            titles[scenario.Id] = scenario.Name;
            foreach (var examples in scenario.Examples)
            {
                var header = examples.TableHeader?.Cells.Select(c => c.Value).ToList() ?? [];
                foreach (var row in examples.TableBody)
                    rows[row.Id] = row
                        .Cells.Select(
                            (c, i) =>
                                KeyValuePair.Create(i < header.Count ? header[i] : "", c.Value)
                        )
                        .ToList();
            }
        }
        foreach (var child in document.Feature.Children)
        {
            if (child.Scenario is { } scenario)
                Scenario(scenario);
            if (child.Rule is { } rule)
                foreach (var ruleChild in rule.Children)
                    if (ruleChild.Scenario is { } ruleScenario)
                        Scenario(ruleScenario);
        }
        return (titles, rows);
    }
}
