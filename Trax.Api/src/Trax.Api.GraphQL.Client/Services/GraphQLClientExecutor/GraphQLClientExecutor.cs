using Microsoft.Extensions.Logging;

namespace Trax.Api.GraphQL.Client;

/// <summary>
/// An <see cref="IGraphQLClientExecutor"/> built by hand. <c>AddTraxGraphQLClient</c> registers its own, so resolve
/// <see cref="IGraphQLClientExecutor"/> instead. Response-shape drift is logged under the
/// <c>ILogger&lt;GraphQLClientExecutor&gt;</c> category.
/// </summary>
/// <remarks>
/// Obsolete: <c>Trax.Client</c> is the .NET client for any GraphQL schema. It sends queries and mutations, and follows
/// subscriptions over graphql-transport-ws, which this executor refuses. This type is removed at the next major.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/client-api/dotnet-client">Trax.Client, its replacement</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/graphql-client/i-graphql-client-executor">SDK reference</seealso>
[Obsolete(
    "GraphQLClientExecutor is replaced by Trax.Client's TraxClient, the .NET client for any schema, which also follows "
        + "subscriptions: https://traxsharp.net/docs/sdk-reference/client-api/dotnet-client. It is removed at the next major."
)]
public class GraphQLClientExecutor : IGraphQLClientExecutor
{
    private readonly ClientExecutor _executor;

    /// <summary>Creates an executor over a validator and a configuration.</summary>
    /// <param name="validator">Validates each query before it is sent.</param>
    /// <param name="configuration">Supplies the HTTP client, JSON options and strictness.</param>
    /// <param name="logger">Receives drift warnings under <see cref="ResponseStrictness.WarnOnDrift"/>; optional.</param>
    public GraphQLClientExecutor(
        IGraphQLClientValidator validator,
        IGraphQLClientConfiguration configuration,
        ILogger<GraphQLClientExecutor>? logger = null
    ) => _executor = new ClientExecutor(validator, configuration, logger);

    /// <inheritdoc/>
    public Task<TReturn> Run<TReturn>(
        IGraphQLClientRequest<TReturn> request,
        CancellationToken cancellationToken = default
    ) => _executor.Run(request, cancellationToken);
}
