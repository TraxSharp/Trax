using System.Reflection;
using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.StateMachine.Gherkin;

namespace Trax.Samples.Shared.Testing;

/// <summary>
/// The machines a sample commits in its <c>machines/</c> directory are what its features and lexicon derive today, as
/// <c>trax machine from-gherkin --check</c> checks them (ADR <c>Trax.Docs/adr/0058</c>): one <c>.ir.json</c> per machine
/// and no other, <c>host.json</c>, <c>access.txt</c> and <c>glossary.json</c>. Every sample with a <c>.lexicon</c> calls
/// it, which <c>LexiconsAreCheckedTests</c> in Trax.Samples.Tests.Meta holds.
/// </summary>
public static class CommittedMachines
{
    /// <summary>
    /// Fails, naming every file, when a file in <paramref name="machines"/> is missing, stale or no longer derived.
    /// </summary>
    /// <param name="features">The directory with the sample's <c>.feature</c> files and its lexicon.</param>
    /// <param name="machines">The directory <c>trax machine from-gherkin</c> writes.</param>
    /// <param name="trains">The assemblies the lexicon's trains are read from, as the host reads them.</param>
    public static async Task AssertCurrentAsync(
        string features,
        string machines,
        IEnumerable<Assembly>? trains = null
    )
    {
        var lexicon = Lexicon.ReadDirectory(features, trains).NotNull();
        var glossary = lexicon.GlossaryOrThrow();
        var files = new List<FeatureFile>();
        foreach (
            var path in Directory.GetFiles(features, "*.feature").Order(StringComparer.Ordinal)
        )
            files.Add(
                new FeatureFile(
                    Path.GetFileName(path),
                    await File.ReadAllTextAsync(path).ConfigureAwait(false)
                )
            );
        var derived = FeatureMachines.Derive(glossary, files);
        derived.Succeeded.Should().BeTrue(string.Join('\n', derived.Problems));

        // The files from-gherkin writes, as it writes them.
        var expected = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, ir) in derived.Irs)
            expected[id + ".ir.json"] = ir + "\n";
        expected["host.json"] = derived.Host.NotNull() + "\n";
        expected["access.txt"] = derived.Access.NotNull();
        expected["glossary.json"] = lexicon.Json.NotNull();

        var drift = new List<string>();
        foreach (var (name, text) in expected)
        {
            var path = Path.Combine(machines, name);
            if (!File.Exists(path))
                drift.Add($"{name} is missing");
            else if (
                !string.Equals(
                    Lf(await File.ReadAllTextAsync(path).ConfigureAwait(false)),
                    text,
                    StringComparison.Ordinal
                )
            )
                drift.Add($"{name} is stale");
        }
        foreach (var path in Directory.GetFiles(machines, "*.ir.json"))
            if (!expected.ContainsKey(Path.GetFileName(path)))
                drift.Add($"{Path.GetFileName(path)} no longer derives");

        drift.Should().BeEmpty($"the files in {machines} are stale: run trax machine from-gherkin");
    }

    // A checkout with CRLF line endings holds the same files, as trax machine from-gherkin --check reads them.
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
