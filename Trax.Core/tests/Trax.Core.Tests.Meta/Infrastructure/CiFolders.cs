using System.Text.Json;

namespace Trax.Core.Tests.Meta.Infrastructure;

/// <summary>
/// The folders CI builds, read from <c>.github/ci/packages.json</c>, so a guard that must cover
/// every folder learns about a new one from the same file CI does instead of from a list in the
/// guard.
/// </summary>
internal static class CiFolders
{
    private static readonly JsonDocument Packages = JsonDocument.Parse(
        File.ReadAllText(MonorepoRoot.Combine(".github", "ci", "packages.json"))
    );

    /// <summary>Every folder with an entry under <c>packages</c>.</summary>
    public static IReadOnlyList<string> All =>
        Entries("packages")
            .Select(Folder)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Every folder CI builds with .NET: a <c>packages</c> or <c>suites</c> entry with a
    /// <c>dotnet</c> block, by the folder that entry names (<c>Trax.StateMachine/dotnet</c> for the
    /// machines).
    /// </summary>
    public static IReadOnlyList<string> Dotnet =>
        Entries("packages")
            .Concat(Entries("suites"))
            .Where(entry => entry.TryGetProperty("dotnet", out _))
            .Select(Folder)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Each folder whose entry has an <c>adr</c> block, with the corpus it names
    /// (<c>adr-root</c>, relative to the folder): the corpora CI's <c>adr-guard</c> job checks.
    /// </summary>
    public static IReadOnlyDictionary<string, string> AdrRoots =>
        Entries("packages")
            .Where(entry => entry.TryGetProperty("adr", out _))
            .ToDictionary(
                Folder,
                entry =>
                    entry.GetProperty("adr").GetProperty("adr-root").GetString() ?? string.Empty,
                StringComparer.Ordinal
            );

    private static IEnumerable<JsonElement> Entries(string key) =>
        Packages.RootElement.GetProperty(key).EnumerateArray();

    private static string Folder(JsonElement entry) =>
        entry.GetProperty("folder").GetString()
        ?? throw new InvalidOperationException(
            "an entry in .github/ci/packages.json has a null folder"
        );
}
