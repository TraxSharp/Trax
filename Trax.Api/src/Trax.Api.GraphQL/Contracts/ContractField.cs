namespace Trax.Api.GraphQL.Contracts;

/// <summary>One mapped root field of a contract schema, as its builder described it.</summary>
/// <param name="Coordinate">The field's schema coordinate, such as <c>Query.item</c>.</param>
/// <param name="Train">The train that answers a query or mutation field.</param>
/// <param name="IdempotencyPath">The argument path of a mutation's idempotency key.</param>
/// <param name="Topic">The topic train of a subscription field.</param>
/// <param name="AnswerWith">The train that answers each of a subscription's events.</param>
internal sealed record ContractField(
    string Coordinate,
    Type? Train,
    string? IdempotencyPath,
    Type? Topic,
    Type? AnswerWith
)
{
    /// <summary>The root type's name, before the dot.</summary>
    public string TypeName =>
        Coordinate[..Math.Max(0, Coordinate.IndexOf('.', StringComparison.Ordinal))];

    /// <summary>The field's name, after the dot.</summary>
    public string FieldName =>
        Coordinate[(Coordinate.IndexOf('.', StringComparison.Ordinal) + 1)..];
}
