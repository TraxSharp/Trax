using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Api.Tests.Meta.Tests;

/// <summary>
/// No message this folder writes counts with a parenthesised plural: <c>3 runs</c>, never
/// <c>3 run(s)</c>. The C# side says it with <c>Plural.Of</c> (Trax.Api.Text), the console with
/// <c>plural</c> (<c>src/lib/plural.ts</c>). The scan reads the string literals of every C# file
/// under <c>src</c>, interpolated and raw ones included, and the string literals, template literals
/// and JSX text of every <c>.ts</c> and <c>.tsx</c> file under the console's <c>ClientApp/src</c>,
/// so a stub, a story or the mock store cannot keep the old form either.
/// </summary>
/// <remarks>
/// <para>Not ADR-enforcing: it pins how a message reads, a matter of style with no trade-off
/// between real options behind it.</para>
/// </remarks>
[TestFixture]
public partial class NoParenthesisedPluralsTests
{
    private const string ConsoleSource = "src/Trax.Api.Dashboard/ClientApp/src";

    [GeneratedRegex(@"[a-z]\(s\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Parenthesised { get; }

    // A template literal's text after a hole starts with '}', so "${noun}(s)" is caught too.
    [GeneratedRegex(@"[a-z}]\(s\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ParenthesisedInScript { get; }

    // JSX text between a tag or an expression and the next tag: "{n} unsaved change(s)</span>".
    [GeneratedRegex(
        @"[>}][^<>{}=;()]*[a-z]\(s\)[^<>{}=;()]*<",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex JsxText { get; }

    [Test]
    public void No_message_counts_with_a_parenthesised_plural()
    {
        var offenders = new List<string>();
        foreach (var file in SourceFiles.CSharp("src"))
            offenders.AddRange(CSharpHits(File.ReadAllText(file)).Select(l => At(file, l)));

        var console = RepoRoot.Combine(ConsoleSource.Split('/'));
        Directory.Exists(console).Should().BeTrue($"{ConsoleSource} is scanned");
        foreach (var file in Directory.EnumerateFiles(console, "*.*", SearchOption.AllDirectories))
        {
            if (
                file.Contains(
                    $"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
                || !(
                    file.EndsWith(".ts", StringComparison.Ordinal)
                    || file.EndsWith(".tsx", StringComparison.Ordinal)
                )
            )
                continue;
            offenders.AddRange(ScriptHits(File.ReadAllText(file)).Select(l => At(file, l)));
        }

        string.Join(Environment.NewLine, offenders)
            .Should()
            .BeEmpty(
                "a count reads \"3 runs\" or \"1 run\", never \"3 run(s)\". Use Plural.Of in C# "
                    + "and plural() in the console"
            );
    }

    [TestCase("class C { string M(int n) => $\"{n} run(s)\"; }")]
    [TestCase("class C { string M(int n) => n + \" dead letter(s)\"; }")]
    [TestCase("class C { string M(string noun, int n) => $\"{n} {noun}(s)\"; }")]
    [TestCase("class C { const string M = \"\"\"manifest(s)\"\"\"; }")]
    public void A_csharp_literal_with_a_parenthesised_plural_is_refused(string source) =>
        CSharpHits(source).Should().ContainSingle();

    [TestCase("class C { void M(string s) { Note(s); var x = s is { } t ? t : s; } }")]
    [TestCase("class C { string M(int n) => $\"{Plural.Of(n, \"run\", \"runs\")}\"; }")]
    // A comment may describe the old form.
    [TestCase("class C { /* never \"3 run(s)\" */ }")]
    public void Csharp_code_and_comments_pass(string source) =>
        CSharpHits(source).Should().BeEmpty();

    [TestCase("const m = `${n} work queue entry(s) cancelled.`;")]
    [TestCase("const m = \"Request cancellation of 3 run(s)?\";")]
    [TestCase("const m = 'dead letter(s)';")]
    [TestCase("const m = `${parts} across ${of} ${noun}(s).`;")]
    [TestCase("const e = <span className=\"x\">{changed.length} unsaved change(s)</span>;")]
    [TestCase("const m = `${a ? `${n} run(s)` : \"none\"}`;")]
    public void A_script_literal_with_a_parenthesised_plural_is_refused(string source) =>
        ScriptHits(source).Should().ContainSingle();

    [TestCase("for (const s of all) if (!depth.has(s)) depth.set(s, ++last);")]
    [TestCase("const r = /run\\(s\\)\"/; const k = keyOf(s);")]
    [TestCase("// never \"3 run(s)\"\nconst m = plural(n, \"run\", \"runs\");")]
    [TestCase("const e = <li key={keyOf(s)}>{label(s)}</li>;")]
    public void Script_code_and_comments_pass(string source) =>
        ScriptHits(source).Should().BeEmpty();

    private static string At(string file, int line) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{RepoRoot.Relative(file).Replace('\\', '/')}:{line}"
        );

    // The lines of the C# string literals that hold a parenthesised plural.
    private static IEnumerable<int> CSharpHits(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var hits = new List<SyntaxNode>();

        hits.AddRange(
            root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l =>
                    l.IsKind(SyntaxKind.StringLiteralExpression)
                    && Parenthesised.IsMatch(l.Token.ValueText)
                )
        );

        foreach (
            var interpolated in root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>()
        )
        {
            var contents = interpolated.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (contents[i] is not InterpolatedStringTextSyntax text)
                    continue;
                var value = text.TextToken.ValueText;
                var afterHole =
                    i > 0
                    && contents[i - 1] is InterpolationSyntax
                    && value.StartsWith("(s)", StringComparison.Ordinal);
                if (afterHole || Parenthesised.IsMatch(value))
                {
                    hits.Add(interpolated);
                    break;
                }
            }
        }

        return hits.Select(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
            .Distinct();
    }

    // The lines of the TypeScript literals and JSX text that hold a parenthesised plural.
    private static IEnumerable<int> ScriptHits(string source)
    {
        var (literals, code) = ScriptScanner.Split(source);
        var lines = new SortedSet<int>();
        foreach (var (offset, text) in literals)
            if (ParenthesisedInScript.IsMatch(text))
                lines.Add(LineOf(source, offset));
        foreach (Match m in JsxText.Matches(code))
            lines.Add(LineOf(source, m.Index));
        return lines;
    }

    private static int LineOf(string source, int offset) =>
        source.AsSpan(0, Math.Min(offset, source.Length)).Count('\n') + 1;

    /// <summary>
    /// Splits TypeScript into its literal text and its code. Each string literal, and each run of
    /// a template literal's text between its holes, is returned with its offset; a hole's text
    /// starts with what follows the hole, so <c>${noun}(s)</c> reads as <c>}(s)</c>. The code is
    /// the source with every literal and comment blanked, offsets kept, for the JSX text scan.
    /// </summary>
    private static class ScriptScanner
    {
        public static (List<(int Offset, string Text)> Literals, string Code) Split(string source)
        {
            var literals = new List<(int, string)>();
            var code = source.ToCharArray();
            Code(source, code, literals, 0, closeOnBrace: false);
            return (literals, new string(code));
        }

        // Scans code from i; with closeOnBrace, returns after the brace that closes a template hole.
        private static int Code(
            string s,
            char[] code,
            List<(int, string)> literals,
            int i,
            bool closeOnBrace
        )
        {
            var depth = 0;
            while (i < s.Length)
            {
                var c = s[i];
                if (c == '{')
                    depth++;
                else if (c == '}')
                {
                    if (closeOnBrace && depth == 0)
                        return i + 1;
                    depth--;
                }

                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
                {
                    var end = s.IndexOf('\n', i);
                    end = end < 0 ? s.Length : end;
                    Blank(code, i, end);
                    i = end;
                }
                else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? s.Length : end + 2;
                    Blank(code, i, end);
                    i = end;
                }
                else if (c == '/' && StartsRegex(s, i))
                    i = SkipRegex(s, code, i);
                else if (c is '"' or '\'')
                    i = Quoted(s, code, literals, i, c);
                else if (c == '`')
                    i = Template(s, code, literals, i + 1);
                else
                    i++;
            }
            return i;
        }

        private static int Quoted(
            string s,
            char[] code,
            List<(int, string)> literals,
            int i,
            char q
        )
        {
            var text = new StringBuilder();
            var j = i + 1;
            while (j < s.Length && s[j] != q && s[j] != '\n')
            {
                if (s[j] == '\\' && j + 1 < s.Length)
                {
                    text.Append(s[j + 1]);
                    j += 2;
                    continue;
                }
                text.Append(s[j]);
                j++;
            }
            literals.Add((i, text.ToString()));
            Blank(code, i + 1, j);
            return Math.Min(j + 1, s.Length);
        }

        private static int Template(string s, char[] code, List<(int, string)> literals, int i)
        {
            var start = i;
            var text = new StringBuilder();
            while (i < s.Length)
            {
                var c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    text.Append(s[i + 1]);
                    Blank(code, i, i + 2);
                    i += 2;
                    continue;
                }
                if (c == '`')
                {
                    literals.Add((start, text.ToString()));
                    return i + 1;
                }
                if (c == '$' && i + 1 < s.Length && s[i + 1] == '{')
                {
                    literals.Add((start, text.ToString()));
                    i = Code(s, code, literals, i + 2, closeOnBrace: true);
                    start = i;
                    text.Clear().Append('}');
                    continue;
                }
                text.Append(c);
                if (c != '\n')
                    code[i] = ' ';
                i++;
            }
            literals.Add((start, text.ToString()));
            return i;
        }

        // A '/' starts a regular expression where an operand is expected, not after one.
        private static bool StartsRegex(string s, int i)
        {
            var k = i - 1;
            while (k >= 0 && s[k] is ' ' or '\t')
                k--;
            if (k < 0)
                return true;
            if ("(,=:[!&|?{};+-*%<>~^".Contains(s[k], StringComparison.Ordinal))
                return true;
            var word = k;
            while (word >= 0 && char.IsLetter(s[word]))
                word--;
            return s.AsSpan(word + 1, k - word) is "return" or "typeof" or "case";
        }

        private static int SkipRegex(string s, char[] code, int i)
        {
            var j = i + 1;
            var inClass = false;
            while (j < s.Length && s[j] != '\n')
            {
                if (s[j] == '\\')
                {
                    j += 2;
                    continue;
                }
                if (s[j] == '[')
                    inClass = true;
                else if (s[j] == ']')
                    inClass = false;
                else if (s[j] == '/' && !inClass)
                    break;
                j++;
            }
            Blank(code, i, Math.Min(j + 1, s.Length));
            return Math.Min(j + 1, s.Length);
        }

        private static void Blank(char[] code, int from, int to)
        {
            for (var k = from; k < to && k < code.Length; k++)
                if (code[k] != '\n')
                    code[k] = ' ';
        }
    }
}
