namespace Trax.Effect.Utils;

/// <summary>
/// Makes text storable in a Trax table column.
/// </summary>
internal static class StoredText
{
    /// <summary>
    /// Drops NUL, which Postgres text columns refuse, and cuts to <paramref name="maxLength"/>
    /// UTF-16 units without splitting a surrogate pair, which the database driver cannot encode.
    /// </summary>
    internal static string? Truncate(string? value, int maxLength)
    {
        if (value is null)
            return null;

        if (value.Contains('\0', StringComparison.Ordinal))
            value = value.Replace("\0", string.Empty, StringComparison.Ordinal);

        return Cut(value, maxLength);
    }

    /// <summary>
    /// Cuts to <paramref name="maxLength"/> UTF-16 units without splitting a surrogate pair, and
    /// keeps every NUL, for a column whose provider replaces NUL itself (a run's failure, which the
    /// Postgres provider writes with each NUL as U+FFFD where it stood).
    /// </summary>
    internal static string? Cut(string? value, int maxLength)
    {
        if (value is null || value.Length <= maxLength)
            return value;

        var cut = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..cut];
    }
}
