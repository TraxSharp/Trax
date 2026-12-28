using System.Text.Json.Nodes;
using Trax.StateMachine.Gherkin;

namespace Trax.Docs.Snippets.Tests.Infrastructure;

/// <summary>
/// The quick start's files, read from its fences the way a reader types them in: each fence that
/// names a file (<c>file=features/returns.lexicon</c>) writes it, and a later one for the same
/// file replaces it. What <c>trax machine from-gherkin</c> derives from them is derived here with
/// the library the command runs, and written as the command writes it.
/// </summary>
internal static class QuickStartPage
{
    public const string Page = "getting-started.md";

    public sealed record Shown(string Section, string Language, string? File, string Code);

    /// <summary>What a derivation gave: the glossary, the machines, and the lexicon's JSON.</summary>
    public sealed record Derivation(
        FeatureGlossary Glossary,
        IReadOnlyList<FeatureFile> Features,
        DerivedMachines Machines,
        string GlossaryJson
    );

    public static async Task<IReadOnlyList<Shown>> FencesAsync() =>
        Fences
            .In(Page, await File.ReadAllTextAsync(RepoRoot.Combine(Page)).ConfigureAwait(false))
            .Select(f => new Shown(f.Section ?? "", f.Language, f.File, f.Code))
            .ToList();

    public static bool IsFeatures(string? file) =>
        file?.StartsWith("features/", StringComparison.Ordinal) == true;

    /// <summary>The features files as the sections up to and including <paramref name="last"/> leave them.</summary>
    public static Dictionary<string, string> FeaturesThrough(
        IReadOnlyList<Shown> fences,
        string last
    )
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var sections = fences.Select(f => f.Section).Distinct(StringComparer.Ordinal).ToList();
        var through = sections.IndexOf(last);
        if (through < 0)
            throw new InvalidOperationException($"{Page} has no section '{last}'.");
        foreach (var fence in fences.Where(f => sections.IndexOf(f.Section) <= through))
            if (IsFeatures(fence.File) && fence.File is { } file)
                files[file] = fence.Code;
        return files;
    }

    /// <summary>Derives the machines, failing with the problems when the files do not derive.</summary>
    public static Derivation Derive(string where, Dictionary<string, string> files)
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
        return new Derivation(glossary, features, derived, reading.Json ?? "");
    }

    /// <summary>Writes <c>machines/</c> into <paramref name="directory"/> as <c>from-gherkin --out</c> does.</summary>
    public static async Task WriteMachinesAsync(string directory, Derivation derivation)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        foreach (var (id, ir) in derivation.Machines.Irs)
            await File.WriteAllTextAsync(Path.Combine(directory, id + ".ir.json"), ir + "\n")
                .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(directory, "host.json"),
                derivation.Machines.Host + "\n"
            )
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(directory, "access.txt"),
                derivation.Machines.Access
            )
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(directory, "glossary.json"),
                derivation.GlossaryJson
            )
            .ConfigureAwait(false);
    }

    /// <summary>Each JSON document the section prints, one per line of its <c>json</c> fences, in order.</summary>
    public static List<JsonNode> PrintedJson(IReadOnlyList<Shown> fences, string section) =>
        fences
            .Where(f =>
                string.Equals(f.Section, section, StringComparison.Ordinal)
                && string.Equals(f.Language, "json", StringComparison.Ordinal)
            )
            .SelectMany(f => f.Code.Split('\n'))
            .Where(l => l.Trim().Length > 0)
            .Select(l => JsonNode.Parse(l) ?? throw new FormatException(l))
            .ToList();
}
