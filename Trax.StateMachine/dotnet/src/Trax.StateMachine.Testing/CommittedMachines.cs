using System.Reflection;
using Trax.StateMachine.Gherkin;

namespace Trax.StateMachine.Testing;

/// <summary>
/// The machines an app commits beside its features are what its features and lexicon derive today, as
/// <c>trax machine from-gherkin --check</c> checks them (ADR <c>Trax.Docs/adr/0058</c>): one <c>.ir.json</c> per machine
/// and no other, <c>host.json</c>, <c>access.txt</c> and <c>glossary.json</c>. Call it from a test, so a feature changed
/// without regenerating fails the build that changed it.
/// <code>
/// await CommittedMachines.AssertCurrentAsync("features", "machines", [typeof(IPlaceOrderTrain).Assembly]);
/// </code>
/// Framework-agnostic, like <see cref="MachineConformance"/>: <see cref="CheckAsync"/> returns the problems, and
/// <see cref="AssertCurrentAsync"/> throws with all of them.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/effect-statemachine-testing">SDK reference</seealso>
public static class CommittedMachines
{
    /// <summary>
    /// What is wrong with the files in <paramref name="machines"/>, one line per file that is missing, stale or no
    /// longer derived, or the derivation's own problems when the features do not derive. Empty when every file is
    /// current.
    /// </summary>
    /// <param name="features">The directory with the <c>.feature</c> files and the lexicon.</param>
    /// <param name="machines">The directory <c>trax machine from-gherkin</c> writes.</param>
    /// <param name="trainAssemblies">The assemblies the lexicon's trains are read from, as the host reads them.</param>
    /// <param name="cancellationToken">Cancels reading the files.</param>
    /// <exception cref="InvalidOperationException"><paramref name="features"/> holds no lexicon.</exception>
    /// <exception cref="FormatException">The lexicon has problems.</exception>
    public static async Task<IReadOnlyList<string>> CheckAsync(
        string features,
        string machines,
        IEnumerable<Assembly>? trainAssemblies = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(features);
        ArgumentException.ThrowIfNullOrEmpty(machines);
        var lexicon =
            Lexicon.ReadDirectory(features, trainAssemblies)
            ?? throw new InvalidOperationException($"{features} holds no lexicon.");
        var glossary = lexicon.GlossaryOrThrow();
        var files = new List<FeatureFile>();
        foreach (
            var path in Directory.GetFiles(features, "*.feature").Order(StringComparer.Ordinal)
        )
            files.Add(
                new FeatureFile(
                    Path.GetFileName(path),
                    await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)
                )
            );
        var derived = FeatureMachines.Derive(glossary, files);
        if (!derived.Succeeded)
            return [.. derived.Problems.Select(p => $"the features do not derive: {p}")];

        // The files from-gherkin writes, as it writes them.
        var expected = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, ir) in derived.Irs)
            expected[id + ".ir.json"] = ir + "\n";
        expected["host.json"] = derived.Host + "\n";
        expected["access.txt"] = derived.Access ?? "";
        expected["glossary.json"] = lexicon.Json ?? "";

        var drift = new List<string>();
        foreach (var (name, text) in expected)
        {
            var path = Path.Combine(machines, name);
            if (!File.Exists(path))
                drift.Add($"{path} is missing: run trax machine from-gherkin");
            else if (
                !string.Equals(
                    Lf(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)),
                    text,
                    StringComparison.Ordinal
                )
            )
                drift.Add($"{path} is stale: run trax machine from-gherkin");
        }
        if (Directory.Exists(machines))
            foreach (
                var path in Directory.GetFiles(machines, "*.ir.json").Order(StringComparer.Ordinal)
            )
                if (!expected.ContainsKey(Path.GetFileName(path)))
                    drift.Add($"{path} no longer derives from the features: delete it");
        return drift;
    }

    /// <summary>
    /// Throws, naming every file in <paramref name="machines"/> that is missing, stale or no longer derived, when the
    /// committed machines are not what the features derive. See <see cref="CheckAsync"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A file is not current, or the features do not derive.</exception>
    public static async Task AssertCurrentAsync(
        string features,
        string machines,
        IEnumerable<Assembly>? trainAssemblies = null,
        CancellationToken cancellationToken = default
    )
    {
        var problems = await CheckAsync(features, machines, trainAssemblies, cancellationToken)
            .ConfigureAwait(false);
        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"The machines in {machines} are not what the features in {features} derive:\n"
                    + string.Join('\n', problems)
            );
    }

    // A checkout with CRLF line endings holds the same files, as trax machine from-gherkin --check reads them.
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
