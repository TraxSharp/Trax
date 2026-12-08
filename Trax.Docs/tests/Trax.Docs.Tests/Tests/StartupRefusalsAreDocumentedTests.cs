namespace Trax.Docs.Tests.Tests;

/// <summary>
/// Every startup check in Trax.Api (a class deriving from <c>StartupGate</c>, which refuses to start
/// the host) is named on <c>security/startup-refusals.md</c>, whose table of checks says which of
/// the page's refusals it raises.
///
/// <para>The page promises every security posture a host refuses to start with. A new check whose
/// refusal has no row leaves an operator with a stopped host and no page that says why, so the
/// check's name on the page is what this holds; the row it points at is written beside it.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0008-documentation-conventions-are-linted.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0008-documentation-conventions-are-linted.md")]
[TestFixture]
public partial class StartupRefusalsAreDocumentedTests
{
    private const string Adr = "Trax.Docs/adr/0008-documentation-conventions-are-linted.md";

    private const string Page = "security/startup-refusals.md";

    [GeneratedRegex(
        @"\bclass\s+(?<name>\w+)\s*(\([^)]*\))?\s*:\s*StartupGate\b",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex StartupGateClass { get; }

    [Test]
    public async Task Every_startup_check_is_named_on_the_page()
    {
        var page = await File.ReadAllTextAsync(RepoRoot.Combine(Page.Split('/')))
            .ConfigureAwait(false);
        var checks = await ChecksAsync().ConfigureAwait(false);

        checks.Should().Contain("TailscaleTrustValidator", "the scan finds the startup checks");
        checks
            .Where(c => !page.Contains($"`{c}`", StringComparison.Ordinal))
            .Should()
            .BeEmpty(
                $"every StartupGate refuses to start a host, so {Page} names it in its table of "
                    + "checks and has a row for each refusal it raises. See "
                    + Adr
            );
    }

    [TestCase("internal sealed class A(IHostEnvironment e) : StartupGate\n{", "A")]
    [TestCase(
        "internal sealed class B(\n    IOptionsMonitor<JwtBearerOptions> o,\n    IHostEnvironment? e = null\n) : StartupGate",
        "B"
    )]
    [TestCase("internal sealed class C(IServiceProvider sp)\n    : StartupGate", "C")]
    [TestCase("internal sealed class D : StartupGate", "D")]
    public void A_startup_check_is_found_however_it_is_declared(string source, string name) =>
        StartupGateClass.Match(source).Groups["name"].Value.Should().Be(name);

    private static async Task<List<string>> ChecksAsync()
    {
        var src = Path.Combine(RepoRoot.Monorepo, "Trax.Api", "src");
        Directory.Exists(src).Should().BeTrue("the checks are read from Trax.Api/src");
        var checks = new List<string>();
        foreach (var file in RepoRoot.FilesUnder(src, "*.cs"))
        {
            var text = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            foreach (Match m in StartupGateClass.Matches(text))
                checks.Add(m.Groups["name"].Value);
        }
        return checks.Order(StringComparer.Ordinal).ToList();
    }
}
