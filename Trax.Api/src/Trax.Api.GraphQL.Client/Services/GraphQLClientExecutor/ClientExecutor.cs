using System.Text.Json;
using GraphQL.Client.Http;
using GraphQLParser.AST;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Trax.Api.GraphQL.Client;

/// <summary>
/// The <see cref="IGraphQLClientExecutor"/> <c>AddTraxGraphQLClient</c> registers, and the obsolete public
/// <see cref="GraphQLClientExecutor"/> runs through. Response-shape drift is logged under
/// <see cref="LogCategory"/>, the category <c>ILogger&lt;GraphQLClientExecutor&gt;</c> has always written to. Obsolete
/// with the interface it implements; only the obsolete registrations and the obsolete public class reach it.
/// </summary>
[Obsolete(
    "The executor behind IGraphQLClientExecutor, which Trax.Client's TraxClient replaces: "
        + "https://traxsharp.net/docs/sdk-reference/client-api/dotnet-client. It is removed at the next major."
)]
internal sealed class ClientExecutor : IGraphQLClientExecutor
{
    /// <summary>The log category drift warnings are written under: the obsolete public type's full name.</summary>
    internal const string LogCategory = "Trax.Api.GraphQL.Client.GraphQLClientExecutor";

    private readonly IGraphQLClientValidator _validator;
    private readonly IGraphQLClientConfiguration _configuration;
    private readonly ILogger? _logger;

    internal ClientExecutor(
        IGraphQLClientValidator validator,
        IGraphQLClientConfiguration configuration,
        ILogger? logger
    )
    {
        _validator = validator;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Registers the executor over the client's validator and configuration, unkeyed (<paramref name="serviceKey"/> is
    /// <see langword="null"/>) or under <paramref name="serviceKey"/>, resolving both by the same key.
    /// </summary>
    internal static void Register(IServiceCollection services, object? serviceKey)
    {
        if (serviceKey is null)
        {
            services.AddSingleton<IGraphQLClientExecutor>(sp => new ClientExecutor(
                sp.GetRequiredService<IGraphQLClientValidator>(),
                sp.GetRequiredService<IGraphQLClientConfiguration>(),
                Logger(sp)
            ));
            return;
        }

        services.AddKeyedSingleton<IGraphQLClientExecutor>(
            serviceKey,
            (sp, key) =>
                new ClientExecutor(
                    sp.GetRequiredKeyedService<IGraphQLClientValidator>(key),
                    sp.GetRequiredKeyedService<IGraphQLClientConfiguration>(key),
                    Logger(sp)
                )
        );
    }

    // The drift logger, under the category ILogger<GraphQLClientExecutor> has always written to; none when the app
    // registers no logging.
    private static ILogger? Logger(IServiceProvider sp) =>
        sp.GetService<ILoggerFactory>()?.CreateLogger(LogCategory);

    public async Task<TReturn> Run<TReturn>(
        IGraphQLClientRequest<TReturn> request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var operationType = await _validator
            .ValidateAsync(request.Query, cancellationToken)
            .ConfigureAwait(false);

        var httpRequest = new GraphQLHttpRequest(request.Query, request.Variables);

        var response = operationType switch
        {
            OperationType.Query => await _configuration
                .GraphQLHttpClient.SendQueryAsync<JsonElement>(httpRequest, cancellationToken)
                .ConfigureAwait(false),
            OperationType.Mutation => await _configuration
                .GraphQLHttpClient.SendMutationAsync<JsonElement>(httpRequest, cancellationToken)
                .ConfigureAwait(false),
            OperationType.Subscription => throw new NotSupportedException(
                "Subscription operations are not supported by GraphQLClientExecutor: follow a subscription with "
                    + "Trax.Client's TraxClient.SubscribeAsync (https://traxsharp.net/docs/sdk-reference/client-api/dotnet-client)."
            ),
            _ => throw new NotSupportedException($"Unsupported operation type: {operationType}."),
        };

        if (response.Errors is { Length: > 0 })
            throw new GraphQLExecutionException(response.Errors);

        if (
            response.Data.ValueKind == JsonValueKind.Undefined
            || response.Data.ValueKind == JsonValueKind.Null
        )
            throw new GraphQLExecutionException(
                "GraphQL response contained no data.",
                new InvalidOperationException("Response data was null/undefined.")
            );

        if (
            _configuration.ResponseStrictness != ResponseStrictness.Lenient
            && request.UsesDefaultExtractor
        )
        {
            ResponseShapeValidator.Validate(
                request.UnwrapDataElement(response.Data),
                typeof(TReturn),
                _configuration.ResponseStrictness,
                _configuration.JsonSerializerOptions,
                _logger
            );
        }

        return request.Extract(response.Data, _configuration.JsonSerializerOptions);
    }
}
