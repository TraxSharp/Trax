using System.Globalization;
using System.Text;

namespace Trax.Cli.Schema.GraphQL;

/// <summary>
/// Reads a <c>"…"</c> string that runs over several lines, which the GraphQL spec forbids and some
/// schema owners write anyway for a long description, as the <c>"""…"""</c> block string its
/// author meant. Its lines keep their text; the indentation they share is dropped, as a block
/// string's is.
/// </summary>
/// <remarks>
/// A document the spec allows never has a line break inside a <c>"…"</c> string, so such a document
/// is returned unchanged. A string that never closes, or holds an escape GraphQL does not define,
/// is left as written, for the parser to report. Trax.Api.GraphQL reads a contract schema the same way.
/// </remarks>
internal static class WrappedDescriptions
{
    /// <summary><paramref name="sdl"/>, with each wrapped <c>"…"</c> string written as a block string.</summary>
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

    /// <summary>Copies the <c>"…"</c> string at <paramref name="start"/>, as a block string when it is wrapped.</summary>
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
            result
                .Append("\"\"\"")
                .Append(text.Replace("\"\"\"", "\\\"\"\"", StringComparison.Ordinal))
                // On a line of its own, so a closing quote in the text cannot join the delimiter;
                // a block string drops the blank last line.
                .Append('\n')
                .Append("\"\"\"");
        else
            result.Append(sdl, start, end - start);
        return end;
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
