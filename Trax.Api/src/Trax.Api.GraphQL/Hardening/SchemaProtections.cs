using HotChocolate.CostAnalysis;
using Microsoft.AspNetCore.Http;

namespace Trax.Api.GraphQL.Hardening;

/// <summary>
/// One schema's protections as values: the trax schema's, copied with <see cref="From"/>, then
/// changed where a contract schema's builder overrides one.
/// </summary>
internal sealed record SchemaProtections : ISchemaProtections
{
    public required int MaxExecutionDepth { get; init; }

    public Action<CostOptions>? CostOverride { get; init; }

    public Predicate<HttpContext>? IntrospectionPredicate { get; init; }

    public required int MaxOperationsPerRequest { get; init; }

    public required int MaxOperationsPerConnection { get; init; }

    public required TimeSpan MaxConnectionLifetime { get; init; }

    public required TimeSpan ConnectionCredentialRecheckInterval { get; init; }

    public bool AuthorizationRequired { get; init; }

    public string? AuthorizationPolicy { get; init; }

    public bool GetRequestsAllowed { get; init; }

    public IReadOnlyList<string>? SocketAllowedOrigins { get; init; }

    /// <summary>
    /// The code the endpoint policy refuses an unauthenticated caller with, when the schema has
    /// its own (a contract's <c>UNAUTHENTICATED</c>); null for Trax's <c>TRAX_AUTHORIZATION</c>.
    /// </summary>
    public string? UnauthenticatedCode { get; init; }

    /// <summary>
    /// Whether the schema carries HotChocolate's <c>@authorize</c> directive. A contract schema
    /// does not: its trains' rules decide, and it serves no type or directive its file lacks.
    /// </summary>
    public bool AuthorizeDirective { get; init; } = true;

    /// <summary>A copy of <paramref name="source"/>'s protections.</summary>
    public static SchemaProtections From(ISchemaProtections source) =>
        new()
        {
            MaxExecutionDepth = source.MaxExecutionDepth,
            CostOverride = source.CostOverride,
            IntrospectionPredicate = source.IntrospectionPredicate,
            MaxOperationsPerRequest = source.MaxOperationsPerRequest,
            MaxOperationsPerConnection = source.MaxOperationsPerConnection,
            MaxConnectionLifetime = source.MaxConnectionLifetime,
            ConnectionCredentialRecheckInterval = source.ConnectionCredentialRecheckInterval,
            AuthorizationRequired = source.AuthorizationRequired,
            AuthorizationPolicy = source.AuthorizationPolicy,
            GetRequestsAllowed = source.GetRequestsAllowed,
            SocketAllowedOrigins = source.SocketAllowedOrigins,
        };
}
