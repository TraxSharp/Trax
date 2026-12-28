using Trax.StateMachine.Gherkin;

namespace Trax.Docs.Snippets.Tests.Tests;

/// <summary>
/// The quick start's scenarios and lexicon derive and pass, at every step that shows them, as
/// <c>trax machine from-gherkin</c> and <c>trax machine run</c> would answer a reader who typed
/// them in (<see cref="QuickStartPage"/> reads the files from the page). Each section that shows a
/// features file is checked with the files as that section leaves them. A
/// <c>file=machines/access.txt</c> fence must be the access report derivation writes.
/// <see cref="QuickStartHostTests"/> serves what this derives and sends the page's requests.
/// </summary>
[TestFixture]
public class QuickStartScenariosTests
{
    private const string Access = "machines/access.txt";

    [Test]
    public async Task EveryStepsScenarios_DeriveAndPass()
    {
        var fences = await QuickStartPage.FencesAsync().ConfigureAwait(false);
        var checkedSections = 0;
        foreach (var section in fences.Select(f => f.Section).Distinct(StringComparer.Ordinal))
        {
            var here = fences
                .Where(f => string.Equals(f.Section, section, StringComparison.Ordinal))
                .ToList();
            var access = here.LastOrDefault(f =>
                string.Equals(f.File, Access, StringComparison.Ordinal)
            );
            if (!here.Exists(f => QuickStartPage.IsFeatures(f.File)) && access is null)
                continue;

            var where = $"{QuickStartPage.Page}, section '{section}'";
            var derivation = QuickStartPage.Derive(
                where,
                QuickStartPage.FeaturesThrough(fences, section)
            );
            if (access is not null)
                Lines(derivation.Machines.Access ?? "").Should().Equal(Lines(access.Code), where);

            var report = FeatureMachines.Run(
                derivation.Glossary,
                derivation.Features,
                derivation.Machines
            );
            report.Passed.Should().BeTrue($"{where}: {Failures(report)}");
            checkedSections++;
        }

        checkedSections.Should().BeGreaterThan(1);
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
