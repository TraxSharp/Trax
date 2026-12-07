using HotChocolate.CostAnalysis;
using Microsoft.AspNetCore.Http;

namespace Trax.Api.GraphQL.Hardening;

/// <summary>
/// The protections one Trax-built schema is served with: its limits, its introspection decision,
/// its endpoint policy, its transport rules and its socket rules. The trax schema reads them from
/// the GraphQL builder; a contract schema inherits them and may override any of them.
/// </summary>
/// <remarks>
/// <see cref="TraxSchemaHardening"/> applies one set of these to a schema, so every schema Trax
/// builds is held to the same rules, whoever wrote its document.
/// </remarks>
internal interface ISchemaProtections
{
    /// <summary>The deepest a query may reach (default 15).</summary>
    int MaxExecutionDepth { get; }

    /// <summary>The host's cost-analysis override, applied after Trax's defaults.</summary>
    Action<CostOptions>? CostOverride { get; }

    /// <summary>Who may introspect, per request; null for Development only.</summary>
    Predicate<HttpContext>? IntrospectionPredicate { get; }

    /// <summary>The most top-level selections one request may carry (default 50).</summary>
    int MaxOperationsPerRequest { get; }

    /// <summary>The most operations one socket runs at once (default 100).</summary>
    int MaxOperationsPerConnection { get; }

    /// <summary>How long one socket stays open (default one hour).</summary>
    TimeSpan MaxConnectionLifetime { get; }

    /// <summary>How often a socket's credential and a subscription's rule are checked again.</summary>
    TimeSpan ConnectionCredentialRecheckInterval { get; }

    /// <summary>True when every operation must satisfy the endpoint policy.</summary>
    bool AuthorizationRequired { get; }

    /// <summary>The endpoint policy, or null for the combined Trax policy.</summary>
    string? AuthorizationPolicy { get; }

    /// <summary>True when the host opted into GraphQL over GET.</summary>
    bool GetRequestsAllowed { get; }

    /// <summary>The origins a browser socket may come from, or null for the CORS default policy.</summary>
    IReadOnlyList<string>? SocketAllowedOrigins { get; }
}
