using System.Globalization;

namespace Trax.Docs.Tests.Tests;

/// <summary>
/// Every declaration an SDK reference page's <c>## Signature</c> fences show is the one its
/// package ships: same modifiers, return type, parameter types, names, modifiers and defaults,
/// nullable annotations, type parameters, constraints and accessors, compared with the public
/// API baseline after both are normalised (<see cref="Signatures"/>).
///
/// <para><see cref="SdkReferenceFrontMatterTests"/> checks that each name a fence declares is in
/// the baseline; this checks what is declared with it. A page may leave members out, and may
/// leave bases out of a type's base list: only what it shows is compared. A declaration that
/// elides with <c>...</c> is not compared, and neither is one the baselines do not have by name
/// (the name check reports those). A member shown inside a type is looked up on that type and
/// the types it derives from; one shown on its own is looked up by name.</para>
///
/// <para>A page that simplifies a declaration on purpose lists it in
/// <c>KnownSimplifiedSignatures.txt</c>, with the reason.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0050-docs-pages-are-typed-and-their-code-is-checked-against-the-code.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0050-docs-pages-are-typed-and-their-code-is-checked-against-the-code.md"
)]
[TestFixture]
public class SdkReferenceSignatureTests
{
    private const string Adr =
        "Trax.Docs/adr/0050-docs-pages-are-typed-and-their-code-is-checked-against-the-code.md";

    private const string KnownSimplifiedFile =
        "tests/Trax.Docs.Tests/KnownSimplifiedSignatures.txt";

    /// <summary>A shown declaration that is not the shipped one, with the shipped candidates.</summary>
    private sealed record Mismatch(string Page, string Key, string Report);

    [Test]
    public async Task Every_SignatureDeclaration_MatchesTheBaseline()
    {
        var packable = await Projects.PackableAsync().ConfigureAwait(false);
        var everything = await PublicApi
            .OfFilesAsync(
                packable
                    .Values.Select(p => p.Baseline)
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
            )
            .ConfigureAwait(false);
        var mismatches = new List<Mismatch>();
        var checkedPages = 0;

        foreach (var page in RepoRoot.PublishedPages().Where(DocsSite.IsSdkReferenceLeaf))
        {
            var package = (await FrontMatter.OfPageAsync(page).ConfigureAwait(false)).Scalar(
                "package"
            );
            if (
                package is null
                || !packable.TryGetValue(package, out var project)
                || project.Baseline is null
            )
                continue;

            checkedPages++;
            var markdown = await File.ReadAllTextAsync(RepoRoot.Combine(page.Split('/')))
                .ConfigureAwait(false);
            mismatches.AddRange(Mismatches(page, markdown, everything));
        }

        await AssertAgainstKnownAsync(mismatches, checkedPages).ConfigureAwait(false);
    }

    private static async Task AssertAgainstKnownAsync(List<Mismatch> mismatches, int checkedPages)
    {
        var known = await KnownAsync().ConfigureAwait(false);
        var offenders = mismatches
            .Where(m => !known.ContainsKey(Entry(m)))
            .Select(m => m.Report)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var caught = mismatches.Select(Entry).ToHashSet(StringComparer.Ordinal);
        var stale = known.Keys.Where(k => !caught.Contains(k)).ToList();

        offenders
            .Should()
            .BeEmpty(
                "each declaration a `## Signature` fence shows is the one the page's package "
                    + "ships: its modifiers, return type, parameters (type, name, modifiers, "
                    + "default), nullable annotations, type parameters, constraints and "
                    + "accessors match the public API baseline, and a type's bases are among the "
                    + "shipped type's. Leave a member out rather than show it wrong. "
                    + string.Create(CultureInfo.InvariantCulture, $"Checked {checkedPages} pages. ")
                    + $"See {Adr} and /docs/contributing/writing-docs. Not as shipped:\n  "
                    + string.Join("\n  ", offenders)
            );

        stale
            .Should()
            .BeEmpty(
                $"{KnownSimplifiedFile} lists only declarations a page still shows simplified: "
                    + "delete each entry the test no longer catches. Stale:\n  "
                    + string.Join("\n  ", stale)
            );
    }

    [Test]
    public async Task KnownSimplifiedSignatures_AreSortedUniqueAndGiveAReason()
    {
        var entries = await Ratchet.EntriesAsync(KnownSimplifiedFile).ConfigureAwait(false);

        entries
            .Where(e => Reason(e).Length == 0)
            .Should()
            .BeEmpty(
                $"each entry in {KnownSimplifiedFile} reads `<page> <declaration> | <reason>`"
            );
        Ratchet
            .IsSortedAndUnique(entries.Select(Key).ToList())
            .Should()
            .BeTrue($"{KnownSimplifiedFile} lists each declaration once, in ordinal order.");
    }

    [Test]
    public void AWrongParameterType_Fails_AndAnOmittedMember_DoesNot()
    {
        var baseline = PublicApi.Of(Baseline);

        Check(
                """
                public class ManifestOptions
                {
                    public IList<Exclusion> Exclusions { get; set; }
                }
                """,
                baseline
            )
            .Should()
            .BeEmpty();

        Check(
                """
                public class ManifestOptions
                {
                    public List<Exclusion> Exclusions { get; set; }
                }
                """,
                baseline
            )
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("ManifestOptions.Exclusions");
    }

    [TestCase(
        "public static IServiceCollection AddThing(this IServiceCollection services, string? name = null)",
        true
    )]
    [TestCase(
        "public static IServiceCollection AddThing(this IServiceCollection services, string name = null)",
        false
    )]
    [TestCase(
        "public static IServiceCollection AddThing(this IServiceCollection services, string? name = \"x\")",
        false
    )]
    [TestCase(
        "public static IServiceCollection AddThing(this IServiceCollection services, string? label = null)",
        false
    )]
    [TestCase(
        "public static IServiceCollection AddThing(IServiceCollection services, string? name = null)",
        false
    )]
    [TestCase(
        "public IServiceCollection AddThing(this IServiceCollection services, string? name = null)",
        false
    )]
    [TestCase(
        "public static IServiceCollection AddThing(this IServiceCollection services, string? name = null);",
        true
    )]
    [TestCase(
        "public static IServiceCollection AddThing(this IServiceCollection services, ...)",
        true
    )]
    [TestCase(
        "public static Task<IReadOnlyList<(int Line, string Text)>> Lines<T>(CancellationToken ct = default) where T : class, new()",
        true
    )]
    [TestCase(
        "public static Task<IReadOnlyList<(int Line, string Text)>> Lines<T>(CancellationToken ct = default) where T : class",
        false
    )]
    [TestCase(
        "public static Task<IReadOnlyList<(int Line, string Text)>> Lines<T>(CancellationToken ct = default(CancellationToken)) where T : class, new()",
        true
    )]
    [TestCase(
        "public static Task<List<(int Line, string Text)>> Lines<T>(CancellationToken ct = default) where T : class, new()",
        false
    )]
    [TestCase("public static void Paint(Shade shade = Shade.NotReached)", true)]
    [TestCase("public static void Paint(Shade shade = 0)", true)]
    [TestCase("public static void Paint(Shade shade = Shade.Other)", false)]
    [TestCase("public static void Paint(TimeSpan? after = null)", true)]
    [TestCase("public static void Paint(TimeSpan? after = default)", true)]
    public void AMember_ShownOnItsOwn_IsComparedByName(string shown, bool matches) =>
        Check(shown, PublicApi.Of(Baseline)).Should().HaveCount(matches ? 0 : 1);

    [TestCase(
        "public sealed record ManifestItem(string Id, IManifestProperties Input, string? DependsOn = null);",
        true
    )]
    [TestCase(
        "public record ManifestItem(string Id, IManifestProperties Input, string? DependsOn = null);",
        false
    )]
    [TestCase(
        "public sealed record ManifestItem(string Id, IManifestProperties Input, string DependsOn = null);",
        false
    )]
    [TestCase("public sealed class ManifestItem : IEquatable<ManifestItem> { }", true)]
    [TestCase("public sealed class ManifestItem : IComparable<ManifestItem> { }", false)]
    [TestCase("public sealed class Shade { }", false)]
    [TestCase("public enum Shade { }", true)]
    [TestCase(
        "[Obsolete(\"x\")]\npublic sealed class ManifestItem\n{\n    public string Id { get; init; } = \"\";\n}",
        true
    )]
    [TestCase("public sealed class ManifestItem\n{\n    public string Id { get; set; }\n}", false)]
    [TestCase(
        "public sealed class ManifestItem\n{\n    public string? Id { get; init; }\n}",
        false
    )]
    [TestCase(
        "public sealed class ManifestItem\n{\n    public string Name { get; init; }\n}",
        false
    )]
    [TestCase("public sealed class Missing { }", false)]
    [TestCase("public sealed class Missing\n{\n    public string Name { get; init; }\n}", false)]
    [TestCase("public const long DefaultMaxBytes = 16777216;", true)]
    [TestCase("public const long DefaultMaxBytes = 1024;", false)]
    public void ATypeAndItsMembers_AreComparedOnThatType(string shown, bool matches) =>
        Check(shown, PublicApi.Of(Baseline)).Should().HaveCount(matches ? 0 : 1);

    [Test]
    public void Statements_AndCalls_AreNotDeclarations() =>
        Signatures
            .Read(
                """
                services.AddTrax(trax => trax.AddEffects(e => e.UseInMemory()));
                var x = Build(services);
                return new Widget(1);
                public void Body()
                {
                    DoThing(1);
                    if (x) { Other(); }
                }
                """
            )
            .Select(d => d.Name)
            .Should()
            .Equal("Body");

    private const string Baseline = """
        namespace Trax.Scheduler.Configuration
        {
            public static class ThingExtensions
            {
                public static Microsoft.Extensions.DependencyInjection.IServiceCollection AddThing(this Microsoft.Extensions.DependencyInjection.IServiceCollection services, string? name = null) { }
                public static void Paint(Trax.Scheduler.Configuration.Shade shade = 0) { }
                public static void Paint(System.TimeSpan? after = default) { }
                public static System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<System.ValueTuple<int, string>>> Lines<T>(System.Threading.CancellationToken ct = default)
                    where T :  class, new () { }
            }
            public class ManifestOptions
            {
                public ManifestOptions() { }
                public System.Collections.Generic.IList<Trax.Effect.Models.Manifest.Exclusion> Exclusions { get; set; }
            }
            [System.Obsolete("Use another")]
            public sealed class ManifestItem : System.IEquatable<Trax.Scheduler.Configuration.ManifestItem>
            {
                public const long DefaultMaxBytes = 16777216;
                public ManifestItem(string Id, Trax.Effect.Models.Manifest.IManifestProperties Input, string? DependsOn = null) { }
                public string Id { get; init; }
            }
            public enum Shade
            {
                NotReached = 0,
            }
        }
        """;

    /// <summary>The reports for the code's declarations that are not as the API declares them.</summary>
    private static List<string> Check(string code, PublicApi api) =>
        Mismatches("page.md", $"## Signature\n\n```csharp fragment\n{code}\n```\n", api)
            .Select(m => m.Report)
            .ToList();

    private static IEnumerable<Mismatch> Mismatches(
        string page,
        string markdown,
        PublicApi everything
    )
    {
        foreach (var (fenceLine, code) in SdkReferenceFrontMatterTests.SignatureFences(markdown))
        foreach (var shown in Signatures.Read(code))
        {
            var candidates = Candidates(shown, everything);
            var resolved = shown with { Normal = everything.ResolveEnumDefaults(shown.Normal) };
            if (candidates is null || candidates.Any(c => Signatures.Matches(resolved, c)))
                continue;

            var key =
                shown.IsType || shown.Owner is null ? shown.Name : $"{shown.Owner}.{shown.Name}";
            var line = fenceLine + shown.Line;
            yield return new Mismatch(
                page,
                key,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{page}:{line}  {key}\n      shown:   {Signatures.Describe(shown)}\n      shipped: "
                )
                    + (
                        candidates.Count == 0
                            ? (
                                shown.IsType
                                    ? "no public type of that name"
                                    : $"no member of that name on {shown.Owner}"
                            )
                            : string.Join(
                                "\n               ",
                                candidates
                                    .Select(Signatures.Describe)
                                    .Distinct(StringComparer.Ordinal)
                                    .Take(4)
                            )
                    )
            );
        }
    }

    /// <summary>
    /// The shipped declarations a shown one is compared with, or <see langword="null"/> when it
    /// is not compared. A type: the types of its name in any baseline; none is a mismatch when
    /// the name is in no baseline at all (the type does not ship). A member inside a type the
    /// baselines declare: that type's members of its name, and its bases'; none is a mismatch.
    /// A member inside a type that does not ship is not compared (the type is reported). A member
    /// shown on its own: the members of its name in any baseline (a page may show the overloads
    /// of several packages together); none is left to the name check.
    /// </summary>
    private static IReadOnlyList<Signatures.Declaration>? Candidates(
        Signatures.Declaration shown,
        PublicApi everything
    )
    {
        if (shown.IsType)
            return everything.Types(shown.Name);

        if (shown.Owner is { } owner)
            return everything.Types(owner).Count > 0 ? everything.Members(owner, shown.Name) : null;

        var members = everything.Members(shown.Name);
        return members.Count > 0 ? members : null;
    }

    private static string Entry(Mismatch mismatch) => $"{mismatch.Page} {mismatch.Key}";

    private static string Key(string entry) => entry.Split(" | ")[0].Trim();

    private static string Reason(string entry) =>
        entry.Contains(" | ", StringComparison.Ordinal) ? entry.Split(" | ", 2)[1].Trim() : "";

    private static async Task<Dictionary<string, string>> KnownAsync() =>
        (await Ratchet.EntriesAsync(KnownSimplifiedFile).ConfigureAwait(false))
            .GroupBy(Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Reason(g.First()), StringComparer.Ordinal);
}
