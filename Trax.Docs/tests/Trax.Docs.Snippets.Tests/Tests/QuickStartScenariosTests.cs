using Trax.StateMachine.Gherkin;

namespace Trax.Docs.Snippets.Tests.Tests;

/// <summary>
/// The quick start's scenarios and lexicon derive and pass, at every step that shows them, as
/// <c>trax machine from-gherkin</c> and <c>trax machine run</c> would answer a reader who typed
/// them in. A fence names the file it shows (<c>file=features/returns.lexicon</c>); a later fence
/// for the same file replaces the earlier one, and each section that shows a features file is
/// checked with the files as that section leaves them. A <c>file=machines/access.txt</c> fence
/// must be the access report derivation writes.
/// </summary>
[TestFixture]
public class QuickStartScenariosTests
{
    private const string Page = "getting-started.md";

    private const string Access = "machines/access.txt";

    private sealed record Shown(string Section, string File, string Code);

    [Test]
    public async Task EveryStepsScenarios_DeriveAndPass()
    {
        var markdown = await File.ReadAllTextAsync(RepoRoot.Combine(Page));
        var shown = Fences
            .In(Page, markdown)
            .Where(f => f.File is not null)
            .Select(f => new Shown(f.Section ?? "", f.File ?? "", f.Code))
            .ToList();

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var checkedSections = 0;
        foreach (var section in shown.GroupBy(f => f.Section, StringComparer.Ordinal))
        {
            foreach (var fence in section.Where(f => IsFeatures(f.File)))
                files[fence.File] = fence.Code;

            var access = section.LastOrDefault(f =>
                string.Equals(f.File, Access, StringComparison.Ordinal)
            );
            if (!section.Any(f => IsFeatures(f.File)) && access is null)
                continue;

            Check($"{Page}, section '{section.Key}'", files, access?.Code);
            checkedSections++;
        }

        checkedSections.Should().BeGreaterThan(1);
    }

    private static bool IsFeatures(string file) =>
        file.StartsWith("features/", StringComparison.Ordinal);

    private static void Check(string where, Dictionary<string, string> files, string? access)
    {
        var lexicon = files.Single(f => f.Key.EndsWith(".lexicon", StringComparison.Ordinal));
        var reading = Lexicon.Read(lexicon.Key, lexicon.Value);
        reading.Succeeded.Should().BeTrue($"{where}: {string.Join('\n', reading.Problems)}");

        var features = files
            .Where(f => f.Key.EndsWith(".feature", StringComparison.Ordinal))
            .Select(f => new FeatureFile(f.Key, f.Value))
            .ToList();
        var glossary = reading.GlossaryOrThrow();
        var derived = FeatureMachines.Derive(glossary, features);
        derived.Succeeded.Should().BeTrue($"{where}: {string.Join('\n', derived.Problems)}");

        if (access is not null)
            Lines(derived.Access ?? "").Should().Equal(Lines(access), where);

        var report = FeatureMachines.Run(glossary, features, derived);
        report.Passed.Should().BeTrue($"{where}: {Failures(report)}");
    }

    private static string Failures(FeatureRunReport report) =>
        string.Join(
            '\n',
            report
                .Problems.Select(p => p.ToString())
                .Concat(
                    report.Scenarios.SelectMany(s =>
                        s.Steps.Where(st => st.Message is not null)
                            .Select(st => $"{s.Name}: {st.Text}: {st.Message}")
                    )
                )
        );

    private static List<string> Lines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(l => l.TrimEnd())
            .Where(l => l.Length > 0)
            .ToList();
}
