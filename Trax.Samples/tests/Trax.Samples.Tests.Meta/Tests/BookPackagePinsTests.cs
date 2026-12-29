using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.Samples.Tests.Meta.Tests;

/// <summary>
/// The book's three solutions (<c>book/Shopfront</c>, <c>book/ShopfrontPlain</c>, <c>book/ShopfrontRecordings</c>)
/// pin their packages in <c>Directory.Packages.props</c> files of their own, outside the root's, which Dependabot
/// does not read and the root's orphan-pin guard does not see. So their pins are held to pins that do move: the
/// two shops pin each third-party package at the version the root pins it, and the recorder pins what Shopfront's
/// tests resolve, as its file says. A root bump then fails here until the book follows it. Each also fails its
/// build on a known advisory, as every folder does.
///
/// <para>Enforces <c>Trax.Docs/adr/0015-every-packageversion-names-a-referenced-package.md</c> for the book: a
/// pin there cannot freeze unseen.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0015-every-packageversion-names-a-referenced-package.md")]
[TestFixture]
public class BookPackagePinsTests
{
    private static readonly string[] Books = ["Shopfront", "ShopfrontPlain", "ShopfrontRecordings"];

    [TestCase("Shopfront")]
    [TestCase("ShopfrontPlain")]
    public void A_shop_pins_what_the_root_pins(string book)
    {
        var root = Pins(MonorepoRoot.Combine("Directory.Packages.props"));
        var problems = new List<string>();
        foreach (var file in new[] { "Directory.Packages.props", "Directory.Build.props" })
        foreach (var (name, version) in Pins(RepoRoot.Combine("book", book, file)))
        {
            if (name.StartsWith("Trax.", StringComparison.Ordinal))
                continue;
            if (!root.TryGetValue(name, out var pinned))
                problems.Add($"{book}/{file}: {name} {version}, which the root does not pin");
            else if (!string.Equals(pinned, version, StringComparison.Ordinal))
                problems.Add($"{book}/{file}: {name} {version}, the root pins {pinned}");
        }

        problems
            .Should()
            .BeEmpty(
                "the book's pins are moved by hand, so each follows the root's, which Dependabot moves: set "
                    + "the version the root pins (and regenerate the book's lockfiles)"
            );
    }

    [Test]
    public void The_recorder_pins_what_Shopfronts_tests_resolve()
    {
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lockfile = JsonNode
            .Parse(
                File.ReadAllText(
                    RepoRoot.Combine(
                        "book",
                        "Shopfront",
                        "tests",
                        "Shopfront.Tests",
                        "packages.lock.json"
                    )
                )
            )
            .NotNull();
        foreach (var framework in lockfile["dependencies"].NotNull().AsObject())
        foreach (var (name, entry) in framework.Value.NotNull().AsObject())
            if (entry?["resolved"]?.GetValue<string>() is { } version)
                resolved[name] = version;

        var problems = Pins(
                RepoRoot.Combine("book", "ShopfrontRecordings", "Directory.Packages.props")
            )
            .Where(p =>
                !resolved.TryGetValue(p.Key, out var v)
                || !string.Equals(v, p.Value, StringComparison.Ordinal)
            )
            .Select(p =>
                $"{p.Key} {p.Value}, Shopfront's tests resolve {(resolved.TryGetValue(p.Key, out var v) ? v : "nothing")}"
            )
            .ToList();

        problems
            .Should()
            .BeEmpty(
                "the recorder's pins are copied from Shopfront/tests/Shopfront.Tests/packages.lock.json: copy them "
                    + "again when that file moves"
            );
    }

    [Test]
    public void Every_book_fails_its_build_on_a_known_advisory()
    {
        var problems = new List<string>();
        foreach (var book in Books)
        {
            var props = XDocument.Load(RepoRoot.Combine("book", book, "Directory.Build.props"));
            var mode = props
                .Descendants("NuGetAuditMode")
                .Select(e => e.Value.Trim())
                .LastOrDefault();
            if (!string.Equals(mode, "all", StringComparison.Ordinal))
                problems.Add($"{book}: NuGetAuditMode is '{mode}', not all");
            var errors = string.Join(
                ';',
                props.Descendants("WarningsAsErrors").Select(e => e.Value)
            );
            foreach (var code in new[] { "NU1901", "NU1902", "NU1903", "NU1904" })
                if (!errors.Split(';').Contains(code, StringComparer.Ordinal))
                    problems.Add($"{book}: {code} is not an error");
        }

        problems
            .Should()
            .BeEmpty(
                "the book's solutions are restored and built in CI like any folder, and like every folder their "
                    + "Directory.Build.props audits every package and fails on an advisory"
            );
    }

    private static Dictionary<string, string> Pins(string props) =>
        XDocument
            .Load(props)
            .Descendants("PackageVersion")
            .Where(e => e.Attribute("Include") is not null && e.Attribute("Version") is not null)
            .ToDictionary(
                e => e.Attribute("Include").NotNull().Value,
                e => e.Attribute("Version").NotNull().Value,
                StringComparer.OrdinalIgnoreCase
            );
}
