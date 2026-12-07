using System.Globalization;
using System.Text;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Reads a <c>"…"</c> string that runs over several lines, which the GraphQL spec forbids and some
/// schema owners write anyway for a long description, as the text its author meant: its lines, read
/// as a <c>"""…"""</c> block string's are, the indentation they share dropped.
/// </summary>
/// <remarks>
/// <para>
/// The string is written back on its first line as a <c>"…"</c> string, its line breaks as <c>\n</c>
/// escapes, and the line breaks it held follow its closing quote, with the closing quote's column
/// made up in spaces. Every token after it keeps its line and column, so the parser reports an error
/// further down where it is in the file.
/// </para>
/// <para>
/// A document the spec allows never has a line break inside a <c>"…"</c> string, so such a document
/// is returned unchanged. A string that never closes, or holds an escape GraphQL does not define,
/// is left as written, for the parser to report. Trax.Cli and Trax.Api.GraphQL, which may not
/// reference each other, each keep a copy of this file, the same but for its namespace; a test in
/// Trax.Cli.Tests and one in Trax.Api.Tests hold them to it.
/// </para>
/// </remarks>
internal static class WrappedDescriptions
{
    /// <summary><paramref name="sdl"/>, with each wrapped <c>"…"</c> string written on one line.</summary>
    public static string Read(string sdl)
    {
        if (!sdl.Contains('"', StringComparison.Ordinal))
            return sdl;

        var result = new StringBuilder(sdl.Length);
        var i = 0;
        while (i < sdl.Length)
        {
            var c = sdl[i];
            if (c == '#')
                i = CopyComment(sdl, i, result);
            else if (string.CompareOrdinal(sdl, i, "\"\"\"", 0, 3) == 0)
                i = CopyBlockString(sdl, i, result);
            else if (c == '"')
                i = ReadString(sdl, i, result);
            else
            {
                result.Append(c);
                i++;
            }
        }

        return result.ToString();
    }

    private static int CopyComment(string sdl, int start, StringBuilder result)
    {
        var end = sdl.IndexOfAny(['\n', '\r'], start);
        end = end < 0 ? sdl.Length : end;
        result.Append(sdl, start, end - start);
        return end;
    }

    private static int CopyBlockString(string sdl, int start, StringBuilder result)
    {
        var i = start + 3;
        while (i < sdl.Length)
        {
            if (string.CompareOrdinal(sdl, i, "\\\"\"\"", 0, 4) == 0)
                i += 4;
            else if (string.CompareOrdinal(sdl, i, "\"\"\"", 0, 3) == 0)
            {
                i += 3;
                break;
            }
            else
                i++;
        }

        i = Math.Min(i, sdl.Length);
        result.Append(sdl, start, i - start);
        return i;
    }

    /// <summary>Copies the <c>"…"</c> string at <paramref name="start"/>, on one line when it is wrapped.</summary>
    private static int ReadString(string sdl, int start, StringBuilder result)
    {
        var i = start + 1;
        var wrapped = false;
        while (i < sdl.Length && sdl[i] != '"')
        {
            wrapped |= sdl[i] is '\n' or '\r';
            i += sdl[i] == '\\' ? 2 : 1;
        }

        if (i >= sdl.Length)
        {
            // Never closed: the parser says so.
            result.Append(sdl, start, sdl.Length - start);
            return sdl.Length;
        }

        var end = i + 1;
        var raw = sdl.Substring(start + 1, i - start - 1);
        if (wrapped && TryDecode(raw, out var text))
        {
            result.Append('"').Append(Escape(BlockStringValue(text))).Append('"');
            // The string's line breaks, as written, then the closing quote's column on its last line.
            var last = 0;
            for (var at = 0; at < raw.Length; at++)
            {
                if (raw[at] is not ('\n' or '\r'))
                    continue;
                result.Append(raw[at]);
                last = at + 1;
            }
            result.Append(' ', raw.Length - last + 1);
        }
        else
            result.Append(sdl, start, end - start);
        return end;
    }

    /// <summary>
    /// <paramref name="text"/> read as a block string's lines are: the indentation the lines after the first share
    /// dropped, and blank lines at either end removed.
    /// </summary>
    private static string BlockStringValue(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split(['\n', '\r']);
        var common = lines
            .Skip(1)
            .Where(l => !IsBlank(l))
            .Select(l => l.Length - l.AsSpan().TrimStart(" \t").Length)
            .DefaultIfEmpty(0)
            .Min();
        for (var n = 1; n < lines.Length; n++)
            lines[n] = lines[n].Length >= common ? lines[n][common..] : "";
        var first = 0;
        var count = lines.Length;
        while (count > 0 && IsBlank(lines[first]))
        {
            first++;
            count--;
        }
        while (count > 0 && IsBlank(lines[first + count - 1]))
            count--;
        return string.Join('\n', lines, first, count);
    }

    // A line of spaces and tabs only, which a block string's indentation and its blank end lines are made of.
    private static bool IsBlank(string line) => line.AsSpan().TrimStart(" \t").IsEmpty;

    /// <summary><paramref name="value"/> as the body of a <c>"…"</c> string, on one line.</summary>
    private static string Escape(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var c in value)
            escaped.Append(
                c switch
                {
                    '"' => "\\\"",
                    '\\' => "\\\\",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    '\b' => "\\b",
                    '\f' => "\\f",
                    < ' ' => "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture),
                    _ => c.ToString(),
                }
            );
        return escaped.ToString();
    }

    /// <summary>The value of a <c>"…"</c> string's body, its escapes read as GraphQL defines them.</summary>
    private static bool TryDecode(string raw, out string text)
    {
        var value = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\')
            {
                value.Append(raw[i]);
                continue;
            }

            if (++i >= raw.Length)
                break;
            var escaped = raw[i] switch
            {
                '"' => "\"",
                '\\' => "\\",
                '/' => "/",
                'b' => "\b",
                'f' => "\f",
                'n' => "\n",
                'r' => "\r",
                't' => "\t",
                'u' => Unicode(raw, i),
                _ => null,
            };
            if (escaped is null)
            {
                text = raw;
                return false;
            }

            value.Append(escaped);
            if (raw[i] == 'u')
                i += 4;
        }

        text = value.ToString();
        return true;
    }

    private static string? Unicode(string raw, int at) =>
        at + 4 < raw.Length
        && int.TryParse(
            raw.AsSpan(at + 1, 4),
            NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture,
            out var code
        )
            ? ((char)code).ToString()
            : null;
}
