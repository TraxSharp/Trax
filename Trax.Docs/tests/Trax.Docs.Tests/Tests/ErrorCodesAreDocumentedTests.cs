namespace Trax.Docs.Tests.Tests;

/// <summary>
/// Every <c>TRAX_*</c> and <c>PERSISTED_OPERATION_*</c> code Trax.Api raises is on the error-code
/// page, and none is renamed or dropped without the list beside this test saying so.
///
/// <para>The page promises clients that codes do not change and that it lists every one, and a
/// client branches on them. A code is collected as a string literal in <c>Trax.Api/src</c>; the
/// literals that name something else (an environment variable, an audit entry) are listed in
/// <see cref="NotErrorCodes"/> with the reason.</para>
///
/// <para><c>KnownErrorCodes.txt</c> holds every code shipped and only grows: a code in the source
/// that is not in it fails (add it, and its row on the page), and a code in it the source no longer
/// raises fails too, because a client still branches on it.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0008-documentation-conventions-are-linted.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0008-documentation-conventions-are-linted.md")]
[TestFixture]
public partial class ErrorCodesAreDocumentedTests
{
    private const string Adr = "Trax.Docs/adr/0008-documentation-conventions-are-linted.md";

    private const string Page = "sdk-reference/graphql-api/error-codes.md";

    private const string KnownFile = "tests/Trax.Docs.Tests/KnownErrorCodes.txt";

    /// <summary>Literals of the code's shape that are not codes a client receives, each with its reason.</summary>
    private static readonly Dictionary<string, string> NotErrorCodes = new(StringComparer.Ordinal)
    {
        ["TRAX_CONSOLE_API_KEY"] = "An environment variable the terminal console reads.",
        ["TRAX_CONSOLE_HOST"] = "An environment variable the terminal console reads.",
        ["TRAX_CONSOLE_TOKEN"] = "An environment variable the terminal console reads.",
        ["TRAX_SOCKET_REFUSED"] =
            "The audit entry of a socket refused at connection_init; no response carries it. "
            + "Documented on sdk-reference/api-audit/trax-audit-entry.md.",
    };

    [GeneratedRegex(
        "\"(?<code>(TRAX|PERSISTED_OPERATION)_[A-Z_]+)\"",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CodeLiteral { get; }

    [Test]
    public async Task Every_code_the_api_raises_is_on_the_page()
    {
        var page = await File.ReadAllTextAsync(RepoRoot.Combine(Page.Split('/')))
            .ConfigureAwait(false);

        var missing = (await CodesInSourceAsync().ConfigureAwait(false))
            .Where(c => !page.Contains($"`{c}`", StringComparison.Ordinal))
            .ToList();

        missing
            .Should()
            .BeEmpty(
                $"every code a client can receive has a row on {Page}, which promises the full "
                    + $"list. See {Adr}. Missing:\n  "
                    + string.Join("\n  ", missing)
            );
    }

    [Test]
    public async Task The_known_codes_only_grow()
    {
        var known = await Ratchet.EntriesAsync(KnownFile).ConfigureAwait(false);
        var inSource = await CodesInSourceAsync().ConfigureAwait(false);

        Ratchet.IsSortedAndUnique(known).Should().BeTrue($"{KnownFile} is sorted and unique");

        inSource
            .Except(known, StringComparer.Ordinal)
            .Should()
            .BeEmpty($"a new code goes in {KnownFile} and on {Page} in the same change. See {Adr}");
        known
            .Except(inSource, StringComparer.Ordinal)
            .Should()
            .BeEmpty(
                $"a code in {KnownFile} is no longer raised: codes do not change, because clients "
                    + "branch on them. Keep raising it, or, if dropping it is a deliberate break, "
                    + $"remove its line and its row together. See {Adr}"
            );
        known
            .Intersect(NotErrorCodes.Keys, StringComparer.Ordinal)
            .Should()
            .BeEmpty("a literal is either a code or listed as not one");
    }

    [Test]
    public async Task Every_literal_listed_as_not_a_code_is_still_in_the_source()
    {
        var all = await AllLiteralsAsync().ConfigureAwait(false);
        NotErrorCodes.Keys.Where(k => !all.Contains(k)).Should().BeEmpty("a stale entry goes");
    }

    private static async Task<List<string>> CodesInSourceAsync() =>
        (await AllLiteralsAsync().ConfigureAwait(false))
            .Where(c => !NotErrorCodes.ContainsKey(c))
            .Order(StringComparer.Ordinal)
            .ToList();

    private static async Task<HashSet<string>> AllLiteralsAsync()
    {
        var src = Path.Combine(RepoRoot.Monorepo, "Trax.Api", "src");
        Directory.Exists(src).Should().BeTrue("the codes are read from Trax.Api/src");
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in RepoRoot.FilesUnder(src, "*.cs"))
        {
            var text = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            foreach (Match m in CodeLiteral.Matches(text))
                codes.Add(m.Groups["code"].Value);
        }
        return codes;
    }
}
