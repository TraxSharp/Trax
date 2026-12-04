using System.Buffers.Text;
using System.Globalization;
using HotChocolate;
using HotChocolate.Resolvers;
using Trax.Api.GraphQL.Queries;

namespace Trax.Api.GraphQL.TypeModules;

/// <summary>
/// The bounds a paged <c>[TraxQueryModel]</c> field holds its arguments to before the paging
/// middleware builds a query. A page may start at most <c>MaxOffsetSkip</c> rows in, whether the
/// caller names the row with <c>skip</c> or with a cursor, because the database reads and discards
/// every row before it. A negative <c>skip</c> or <c>take</c> is refused rather than handed to the
/// provider, where it means "no limit" to some and an error to others.
/// </summary>
/// <remarks>
/// Registered ahead of the paging middleware and behind the field's <c>@authorize</c>, so a refused
/// request reads nothing and an unauthorized one is told only that.
/// </remarks>
internal static class QueryModelPageBounds
{
    /// <summary>The error code a negative <c>skip</c> or <c>take</c> is refused with.</summary>
    internal const string InvalidPageCode = "TRAX_INVALID_PAGE";

    /// <summary>Guards an offset-paged field: <c>skip</c> 0 to the cap, <c>take</c> not negative.</summary>
    public static FieldMiddleware Offset(int maxSkip) =>
        next =>
            context =>
            {
                if (context.ArgumentValue<int?>("skip") is { } skip)
                {
                    if (skip < 0)
                        throw Invalid("skip");
                    if (skip > maxSkip)
                        throw TooDeep(maxSkip);
                }

                if (context.ArgumentValue<int?>("take") is < 0)
                    throw Invalid("take");

                return next(context);
            };

    /// <summary>
    /// Guards a cursor-paged field: neither cursor may name a row past the cap, and <c>last</c>
    /// needs a <c>before</c> cursor. Without one the page is counted back from the end of the set,
    /// so it starts wherever the set's size puts it, which the guard cannot know without reading.
    /// </summary>
    public static FieldMiddleware Cursor(int maxSkip) =>
        next =>
            context =>
            {
                var before = IndexOf(context.ArgumentValue<string?>("before"));
                if (IndexOf(context.ArgumentValue<string?>("after")) > maxSkip || before > maxSkip)
                    throw TooDeep(maxSkip);

                if (context.ArgumentValue<int?>("last") is not null && before < 0)
                    throw LastWithoutBefore(maxSkip);

                return next(context);
            };

    /// <summary>
    /// The row index a HotChocolate queryable cursor encodes (base64 of the index's digits), or -1
    /// when the value is absent or is not such a cursor; HotChocolate refuses those itself.
    /// </summary>
    internal static long IndexOf(string? cursor)
    {
        // A queryable cursor is base64, so ASCII: anything else is not one, and stays within the buffer.
        if (
            string.IsNullOrEmpty(cursor)
            || cursor.Length > 64
            || !System.Text.Ascii.IsValid(cursor)
        )
            return -1;

        Span<byte> bytes = stackalloc byte[64];
        var written = System.Text.Encoding.UTF8.GetBytes(cursor, bytes);
        var decoded = bytes[..written];
        if (
            Base64.DecodeFromUtf8InPlace(decoded, out var length)
            != System.Buffers.OperationStatus.Done
        )
            return -1;

        return
            Utf8Parser.TryParse(decoded[..length], out long index, out var consumed)
            && consumed == length
            ? index
            : -1;
    }

    private static GraphQLException Invalid(string argument) =>
        new(
            ErrorBuilder
                .New()
                .SetMessage($"{argument} may not be negative.")
                .SetCode(InvalidPageCode)
                .Build()
        );

    private static GraphQLException TooDeep(int maxSkip) =>
        TooDeep(
            maxSkip,
            string.Create(
                CultureInfo.InvariantCulture,
                $"A page may start at most {maxSkip} rows in. Narrow the query with where or order instead."
            )
        );

    private static GraphQLException LastWithoutBefore(int maxSkip) =>
        TooDeep(
            maxSkip,
            string.Create(
                CultureInfo.InvariantCulture,
                $"last needs a before cursor, because a page may start at most {maxSkip} rows in. To read the end of the set, reverse the order and use first."
            )
        );

    private static GraphQLException TooDeep(int maxSkip, string message) =>
        new(
            ErrorBuilder
                .New()
                .SetMessage(message)
                .SetCode(OperationsPageBounds.SkipTooDeepCode)
                .SetExtension("maxSkip", maxSkip)
                .Build()
        );
}
