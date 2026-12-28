using System.CommandLine;
using System.Globalization;
using System.Threading.Tasks;

namespace Trax.Docs.Tests.Tests;

/// <summary>
/// The agent skills, and the pages an agent reads beside them, name only what this checkout ships, and name all of
/// it where an agent looks for it.
///
/// <para>A skill is read in someone else's repository by an agent that cannot see Trax's source, so a command it
/// names that the tool no longer has, or an option spelt the way it was two releases ago, fails at the moment the
/// agent runs it; and a command or lexicon keyword no skill names is one the agent never uses, and works around.
/// <see cref="SkillsAreWellFormedTests"/> checks a skill's form and links and the snippet tests compile its C#; this
/// checks the rest of what it names against the code:</para>
///
/// <list type="bullet">
/// <item>every <c>trax</c> command and option is in <c>reference/cli.md</c>;</item>
/// <item>every <c>trax ...</c> line in a skill's or a page's code is a command the tool has, with options it takes;</item>
/// <item>every <c>trax</c> command is named in some skill, or listed in <see cref="NoSkill"/> with the reason;</item>
/// <item>every lexicon keyword is named in <c>trax-write-machines-as-features</c> and in <c>reference/lexicon.md</c>.</item>
/// </list>
///
/// <para>The command tree is read from <c>TraxCommandLine.CreateAsync</c> and the keywords from the lexicon
/// reader's own list, so a new command or keyword fails here until the docs and skills say it.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md"
)]
[TestFixture]
public partial class SkillsMatchTheShippedSurfaceTests
{
    private const string Adr =
        "Trax.Docs/adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md";

    private const string CliReference = "reference/cli.md";

    private const string LexiconReference = "reference/lexicon.md";

    private const string FeaturesSkill = "skills/trax-write-machines-as-features";

    /// <summary>
    /// Commands no skill needs to name, each with why. A command here is still held to the CLI reference.
    /// </summary>
    private static readonly Dictionary<string, string> NoSkill = new(StringComparer.Ordinal)
    {
        ["machine migrate"] =
            "it is reserved: it says machine migrations are not carried in the IR yet and exits 1",
    };

    [Test]
    public async Task EveryCommandAndOption_IsInTheCliReference()
    {
        var page = await File.ReadAllTextAsync(RepoRoot.Combine(CliReference.Split('/')))
            .ConfigureAwait(false);
        var code = string.Join('\n', MarkdownCode.In(page).Select(c => c.Text));
        var missing = new List<string>();

        foreach (var command in await ShippedSurface.CommandsAsync().ConfigureAwait(false))
        {
            if (!Names(code, $"trax {command.Path}"))
                missing.Add($"trax {command.Path}");
            foreach (var option in command.Options.Where(o => !ShippedSurface.IsBuiltIn(o)))
                if (!Names(code, option.Name))
                    missing.Add($"trax {command.Path} {option.Name}");
        }

        missing
            .Should()
            .BeEmpty(
                $"{CliReference} is where an agent and a reader look up a `trax` command, so every command the "
                    + "tool parses, and every option it takes, is named there in code (`trax machine eval`, "
                    + "`--check`). Document it in the command's section. See "
                    + Adr
                    + ". Not named:\n  "
                    + string.Join("\n  ", missing)
            );
    }

    [Test]
    public async Task EveryTraxCommandLine_InASkillOrPage_IsOneTheToolParses()
    {
        var root = await ShippedSurface.CliAsync().ConfigureAwait(false);
        var offenders = new List<string>();

        foreach (var (file, markdown) in await SkillsAndPagesAsync().ConfigureAwait(false))
        foreach (var (line, text) in Invocations(markdown))
        foreach (var problem in Parse(root, text).Problems)
            offenders.Add(
                string.Create(CultureInfo.InvariantCulture, $"{file}:{line}: `{text}`: {problem}")
            );

        offenders
            .Should()
            .BeEmpty(
                "an agent runs what a skill or a page shows, so every `trax ...` line in their code is a "
                    + "command the tool has, with options that command takes. Fix the line to the command "
                    + $"as {CliReference} documents it. See "
                    + Adr
                    + ". Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public async Task EveryCommand_IsNamedInASkill()
    {
        var root = await ShippedSurface.CliAsync().ConfigureAwait(false);
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, markdown) in await SkillsAsync().ConfigureAwait(false))
        foreach (var (_, text) in Invocations(markdown))
        {
            var path = Parse(root, text).Path;
            while (path.Length > 0)
            {
                named.Add(path);
                var space = path.LastIndexOf(' ');
                path = space < 0 ? "" : path[..space];
            }
        }

        var unnamed = (await ShippedSurface.CommandsAsync().ConfigureAwait(false))
            .Select(c => c.Path)
            .Where(p => !named.Contains(p) && !NoSkill.ContainsKey(p))
            .ToList();
        var stale = NoSkill.Keys.Where(named.Contains).ToList();

        unnamed
            .Should()
            .BeEmpty(
                "a command no skill names is one an agent never reaches for, and it writes SQL or a script in "
                    + "its place. Name it, in code (`trax machine eval ...`), in the skill for the work it does, "
                    + "or list it in NoSkill with the reason. See "
                    + Adr
                    + ". Not named in any skill:\n  "
                    + string.Join("\n  ", unnamed.Select(p => $"trax {p}"))
            );
        stale
            .Should()
            .BeEmpty(
                "a command a skill now names comes off NoSkill:\n  " + string.Join("\n  ", stale)
            );
    }

    [Test]
    public async Task EveryLexiconKeyword_IsInTheFeaturesSkillAndTheLexiconReference()
    {
        var keywords = ShippedSurface.LexiconKeywords();
        keywords
            .Should()
            .NotBeEmpty(
                "the guard reads the lexicon reader's keywords; finding none means it checks nothing"
            );

        var skill = string.Join(
            '\n',
            await Task.WhenAll(
                    Directory
                        .EnumerateFiles(RepoRoot.Combine(FeaturesSkill.Split('/')), "*.md")
                        .Order(StringComparer.Ordinal)
                        .Select(f => File.ReadAllTextAsync(f))
                )
                .ConfigureAwait(false)
        );
        var reference = await File.ReadAllTextAsync(RepoRoot.Combine(LexiconReference.Split('/')))
            .ConfigureAwait(false);

        var missing = keywords
            .SelectMany(k =>
                new[]
                {
                    Keyword(skill, k) ? null : $"{FeaturesSkill}: {k}",
                    Keyword(reference, k) ? null : $"{LexiconReference}: {k}",
                }
            )
            .OfType<string>()
            .ToList();

        missing
            .Should()
            .BeEmpty(
                "an agent writing a lexicon knows only the keywords the features skill names, and works around "
                    + "the rest with a custom rule or a C# machine; the lexicon reference is where it looks one "
                    + "up. Name each keyword in code (`Read by:`) in both. See "
                    + Adr
                    + ". Missing:\n  "
                    + string.Join("\n  ", missing)
            );
    }

    [TestCase("trax machine eval --features features --check")]
    [TestCase("trax machine from-gherkin --features=features --out machines")]
    [TestCase("trax deploy --target aws")]
    [TestCase("trax machine new checkout --help")]
    [TestCase("trax machine show --format mermaid")]
    public async Task Parse_AcceptsALineTheToolTakes(string line) =>
        Parse(await ShippedSurface.CliAsync().ConfigureAwait(false), line)
            .Problems.Should()
            .BeEmpty();

    [TestCase("trax machine evaluate --features features", "no command 'evaluate'")]
    [TestCase("trax machine from-gherkin --feature features", "no option --feature")]
    [TestCase("trax eval", "no command 'eval'")]
    public async Task Parse_RefusesALineTheToolDoesNot(string line, string problem) =>
        Parse(await ShippedSurface.CliAsync().ConfigureAwait(false), line)
            .Problems.Should()
            .ContainSingle()
            .Which.Should()
            .Contain(problem);

    [Test]
    public void Invocations_ReadCodeOnly_AndNotTheNamesThatStartWithTrax() =>
        Invocations(
                "Run `trax machine run --features f`, read trax machine show in prose,\n"
                    + "`trax.deploy.json`, `dotnet new trax-hub`, `/trax/graphql`.\n"
                    + "```bash\ndotnet trax lexicon format --check | tee out\n"
                    + "# what trax deploy writes\ndocker run --name trax -e A=b postgres\n"
                    + "cd app && trax machine show --ascii > out.txt\n```\n"
            )
            .Select(i => i.Text)
            .Should()
            .Equal(
                "trax machine run --features f",
                "trax lexicon format --check",
                "trax machine show --ascii"
            );

    [Test]
    public void Invocations_ReadASpanAcrossALineBreak_AndNotTheProseAfterIt() =>
        Invocations(
                "Run `trax machine\nrun --features f` first. The context (`kubectl config\n"
                    + "current-context`); trax never creates one. `init --target kubernetes` writes it.\n"
            )
            .Select(i => i.Text)
            .Should()
            .Equal("trax machine run --features f");

    [Test]
    public void Keyword_IsCodeThatStartsWithIt() =>
        new[]
        {
            Keyword("`Read by: staff`", "Read by:"),
            Keyword("`System`", "System"),
            Keyword("Read by: staff", "Read by:"),
            Keyword("`System keyed by:`", "System"),
        }
            .Should()
            .Equal(true, true, false, false);

    /// <summary>The command path a line resolves to, and what is wrong with it.</summary>
    private sealed record Parsed(string Path, IReadOnlyList<string> Problems);

    private static Parsed Parse(RootCommand root, string line)
    {
        var problems = new List<string>();
        Command command = root;
        var path = "";
        var inherited = new List<Option>();
        var descending = true;

        foreach (
            var raw in line.Split(
                    [' ', '\t'],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
                .Skip(1)
        )
        {
            var token = raw.Trim('[', ']', ',');
            if (token.Length == 0)
                continue;
            if (token.StartsWith('-') && token.Length > 1 && token[1] is '-' or (>= 'a' and <= 'z'))
            {
                var name = token.Split('=')[0];
                var takes = ShippedSurface
                    .OptionsOf(command, inherited)
                    .SelectMany(ShippedSurface.NamesOf)
                    .Contains(name, StringComparer.Ordinal);
                if (!takes)
                    problems.Add($"`trax {path}` has no option {name}");
                descending = false;
                continue;
            }
            if (!descending)
                continue;
            var sub = command.Subcommands.FirstOrDefault(c =>
                string.Equals(c.Name, token, StringComparison.Ordinal)
            );
            if (sub is not null)
            {
                inherited.AddRange(command.Options.Where(o => o.Recursive));
                command = sub;
                path = path.Length == 0 ? sub.Name : $"{path} {sub.Name}";
                continue;
            }
            if (
                command.Subcommands.Count > 0
                && command.Arguments.Count == 0
                && Word.IsMatch(token)
            )
                problems.Add(
                    path.Length == 0
                        ? $"`trax` has no command '{token}'"
                        : $"`trax {path}` has no command '{token}'"
                );
            if (problems.Count > 0)
                break;
            descending = false;
        }
        return new Parsed(path, problems);
    }

    /// <summary>
    /// Every <c>trax ...</c> command in the code of <paramref name="markdown"/>: a code line, or a command of one
    /// joined by <c>&amp;&amp;</c>, <c>;</c> or a pipe, that starts with <c>trax</c> (or <c>dotnet trax</c>), cut at a
    /// redirect or a note.
    /// </summary>
    private static IEnumerable<(int Line, string Text)> Invocations(string markdown)
    {
        foreach (var code in MarkdownCode.In(markdown))
        {
            var lines = code.Text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                foreach (var command in lines[i].Split(['|', ';', '&']))
                {
                    var match = Invocation.Match(command);
                    if (match.Success)
                        yield return (code.Line + i, match.Groups["command"].Value.Trim());
                }
        }
    }

    private static bool Names(string code, string name) =>
        Regex.IsMatch(
            code,
            $@"(?<![\w-]){Regex.Escape(name)}(?![\w-])",
            RegexOptions.None,
            TimeSpan.FromSeconds(1)
        );

    /// <summary>Whether <paramref name="markdown"/> has a code span or fence line that starts with the keyword.</summary>
    private static bool Keyword(string markdown, string keyword) =>
        MarkdownCode
            .In(markdown)
            .SelectMany(c => c.Text.Split('\n'))
            .Select(l => l.TrimStart())
            .Any(l =>
                l.StartsWith(keyword, StringComparison.Ordinal)
                && Ends(l[keyword.Length..], keyword)
            );

    // "System" is not "System keyed by:" nor "SystemOwned()": a keyword without a colon ends where a word would.
    private static bool Ends(string rest, string keyword) =>
        keyword.EndsWith(':')
        || rest.Length == 0
        || !char.IsLetter(rest[0])
            && !(rest[0] == ' ' && rest.Length > 1 && char.IsLetter(rest[1]));

    private static async Task<List<(string File, string Markdown)>> SkillsAsync()
    {
        var found = new List<(string, string)>();
        foreach (
            var file in Directory
                .EnumerateFiles(RepoRoot.Combine("skills"), "*.md", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
        )
            found.Add(
                (
                    RepoRoot.Relative(file).Replace('\\', '/'),
                    await File.ReadAllTextAsync(file).ConfigureAwait(false)
                )
            );
        return found;
    }

    private static async Task<List<(string File, string Markdown)>> SkillsAndPagesAsync()
    {
        var found = await SkillsAsync().ConfigureAwait(false);
        foreach (var page in RepoRoot.PublishedPages())
            found.Add(
                (
                    page,
                    await File.ReadAllTextAsync(RepoRoot.Combine(page.Split('/')))
                        .ConfigureAwait(false)
                )
            );
        return found;
    }

    // "trax" where a command starts, followed by a word: not an argument (psql -U trax) nor part of a longer name
    // (trax.deploy.json, trax-hub), and not in a comment.
    [GeneratedRegex(
        @"^\s*(?:\$\s+)?(?:dotnet\s+(?:tool\s+run\s+)?)?(?<command>trax(?=[ \t]+[a-z-])[^>#]*)",
        RegexOptions.None,
        1000
    )]
    private static partial Regex Invocation { get; }

    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.None, 1000)]
    private static partial Regex Word { get; }
}
