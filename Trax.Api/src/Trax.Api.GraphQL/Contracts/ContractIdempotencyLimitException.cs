namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// The default idempotency store has no room for a new key: the caller, or every caller together,
/// has <see cref="Limit"/> answers kept. The call runs nothing; it is answered with
/// <c>TRAX_IDEMPOTENCY_LIMIT</c>.
/// </summary>
internal sealed class ContractIdempotencyLimitException(int limit)
    : InvalidOperationException("No new idempotency key is taken until a kept answer expires.")
{
    /// <summary>The limit that was reached.</summary>
    public int Limit { get; } = limit;
}
