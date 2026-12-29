using System.Text;

namespace Trax.Docs.Tests.Infrastructure;

/// <summary>The code a markdown file shows: its fences' bodies and its inline code spans.</summary>
internal static partial class MarkdownCode
{
    /// <summary>One run of code, with the line it starts on.</summary>
    public sealed record Code(int Line, string Text);

    /// <summary>
    /// Every fence body and every inline code span in <paramref name="markdown"/>, in order. A span may run over a
    /// line break inside its paragraph, as markdown reads it; its text then has a space for the break.
    /// </summary>
    public static IEnumerable<Code> In(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var fence = (string?)null;
        var body = new StringBuilder();
        var paragraph = new List<string>();
        var start = 0;
        var codes = new List<Code>();
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (fence is null && trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                codes.AddRange(Spans(paragraph, i - paragraph.Count + 1));
                paragraph.Clear();
                fence = new string('`', trimmed.TakeWhile(c => c == '`').Count());
                start = i + 2;
                body.Clear();
                continue;
            }
            if (fence is not null)
            {
                if (
                    trimmed.StartsWith(fence, StringComparison.Ordinal)
                    && trimmed.Trim('`').Length == 0
                )
                {
                    codes.Add(new Code(start, body.ToString()));
                    fence = null;
                    continue;
                }
                body.Append(lines[i]).Append('\n');
                continue;
            }
            if (trimmed.Length == 0)
            {
                codes.AddRange(Spans(paragraph, i - paragraph.Count + 1));
                paragraph.Clear();
                continue;
            }
            paragraph.Add(lines[i]);
        }
        codes.AddRange(Spans(paragraph, lines.Length - paragraph.Count + 1));
        return codes;
    }

    // The spans of one paragraph, whose first line is line `first`.
    private static IEnumerable<Code> Spans(List<string> paragraph, int first)
    {
        var text = string.Join('\n', paragraph);
        foreach (Match span in Span.Matches(text))
            yield return new Code(
                first + text[..span.Index].Count(c => c == '\n'),
                span.Groups["code"].Value.Replace('\n', ' ')
            );
    }

    [GeneratedRegex(@"(?<ticks>`+)(?<code>[^`]+?)\k<ticks>", RegexOptions.None, 1000)]
    private static partial Regex Span { get; }
}
