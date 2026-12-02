using System.Globalization;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Gherkin;

namespace Trax.Samples.SupportDesk.E2E;

/// <summary>
/// The support desk's features, run on its committed machines in memory, as <c>trax machine run</c> runs them: each
/// decision is answered by the When that names its outcome, so every route is checked with no model, the three a host
/// cannot reach (a decision called off) among them. The committed machines and glossary are what the features and the
/// lexicon derive today, as <c>trax machine from-gherkin --check</c> checks.
/// </summary>
public class InMemoryRunTests
{
    private static string Features => Path.Combine(AppContext.BaseDirectory, "features");

    private static string Machines => Path.Combine(AppContext.BaseDirectory, "machines");

    private static LexiconReading Lexicon =>
        Trax.StateMachine.Gherkin.Lexicon.ReadDirectory(Features).NotNull();

    private static FeatureGlossary Glossary => Lexicon.GlossaryOrThrow();

    private static async Task<FeatureFile[]> FilesAsync()
    {
        var files = new List<FeatureFile>();
        foreach (var p in Directory.GetFiles(Features, "*.feature").Order(StringComparer.Ordinal))
            files.Add(
                new FeatureFile(
                    Path.GetFileName(p),
                    await File.ReadAllTextAsync(p).ConfigureAwait(false)
                )
            );
        return [.. files];
    }

    private static Task<string> ReadAsync(params string[] path) =>
        File.ReadAllTextAsync(Path.Combine(path));

    [Test]
    public async Task Every_scenario_passes_on_the_committed_machines()
    {
        var irs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in Directory.GetFiles(Machines, "*.ir.json"))
            irs[Path.GetFileName(p)[..^".ir.json".Length]] = await ReadAsync(p)
                .ConfigureAwait(false);

        var report = FeatureMachines.Run(
            Glossary,
            await FilesAsync().ConfigureAwait(false),
            irs,
            await ReadAsync(Machines, "host.json").ConfigureAwait(false)
        );

        report.Problems.Should().BeEmpty();
        report
            .Scenarios.Where(s => s.Status != FeatureStatus.Passed)
            .Select(s =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{s.File}:{s.Line} {s.Name}: {s.Steps.FirstOrDefault(x => x.Status == FeatureStatus.Failed)?.Message}"
                )
            )
            .Should()
            .BeEmpty();
        report.Scenarios.Should().HaveCountGreaterThan(20);
    }

    [Test]
    public async Task The_committed_machines_are_what_the_features_derive()
    {
        var derived = FeatureMachines.Derive(Glossary, await FilesAsync().ConfigureAwait(false));

        derived.Succeeded.Should().BeTrue(string.Join('\n', derived.Problems));
        foreach (var (id, ir) in derived.Irs)
            Lf(await ReadAsync(Machines, id + ".ir.json").ConfigureAwait(false))
                .Should()
                .Be(ir + "\n", $"{id}.ir.json is stale: run trax machine from-gherkin");
        Lf(await ReadAsync(Machines, "host.json").ConfigureAwait(false))
            .Should()
            .Be(derived.Host + "\n");
        Lf(await ReadAsync(Machines, "access.txt").ConfigureAwait(false))
            .Should()
            .Be(derived.Access);
        Lf(await ReadAsync(Machines, "glossary.json").ConfigureAwait(false))
            .Should()
            .Be(Lexicon.Json, "glossary.json is stale: run trax machine from-gherkin");
    }

    [Test]
    public async Task Nothing_the_lexicon_names_is_left_out_of_the_features() =>
        FeatureMachines
            .Missing(Glossary, await FilesAsync().ConfigureAwait(false))
            .Should()
            .BeEmpty();

    // The refunds team pays back at most 200 on its own. However sure the decider is that a ticket is a refund, the
    // lexicon's rule on the amount asked for sends a larger one to a person: a Then that says refunds fails.
    [TestCase("is with a person", FeatureStatus.Passed)]
    [TestCase("is with refunds", FeatureStatus.Failed)]
    public async Task A_refund_over_the_limit_goes_to_a_person_whatever_the_decider_says(
        string then,
        FeatureStatus status
    )
    {
        var feature = $$"""
            Feature: A large refund
              Scenario: The decider is sure it is a refund
                Given Ada is a customer
                And Ada has a ticket
                When Ada asks for "900" back on her ticket
                Then Ada's ticket is new
                When Ada sends her ticket saying "Refund my order, it arrived broken"
                Then Ada's ticket is being triaged
                When the ticket goes to refunds
                Then Ada's ticket {{then}}

            """;
        var derived = FeatureMachines.Derive(Glossary, await FilesAsync().ConfigureAwait(false));

        var run = FeatureMachines.Run(
            Glossary,
            [new FeatureFile("large-refund.feature", feature)],
            derived
        );

        run.Scenarios.Should().ContainSingle().Which.Status.Should().Be(status);
    }

    // A checkout with CRLF line endings holds the same files, as trax machine from-gherkin --check reads them.
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
