using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Trax.Api.GraphQL.Contracts;
using Trax.Api.GraphQL.Extensions;

namespace Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;

public partial class TraxGraphQLBuilder
{
    /// <summary>
    /// The answers one caller may have kept at a time by the default idempotency store unless the
    /// host changes it.
    /// </summary>
    public const int DefaultMaxIdempotentAnswersPerCaller =
        InMemoryContractIdempotencyStore.DefaultMaxAnswersPerCaller;

    /// <summary>
    /// The answers the default idempotency store keeps at a time, across every caller, unless the
    /// host changes it.
    /// </summary>
    public const int DefaultMaxIdempotentAnswers =
        InMemoryContractIdempotencyStore.DefaultMaxAnswers;

    internal int MaxIdempotentAnswersPerCallerValue { get; private set; } =
        DefaultMaxIdempotentAnswersPerCaller;

    internal int MaxIdempotentAnswersValue { get; private set; } = DefaultMaxIdempotentAnswers;

    /// <summary>
    /// Sets how many answers of idempotent contract mutations the default store keeps at a time:
    /// <paramref name="perCaller"/> for one caller (<see cref="DefaultMaxIdempotentAnswersPerCaller"/>
    /// by default) and <paramref name="total"/> across every caller
    /// (<see cref="DefaultMaxIdempotentAnswers"/> by default). An answer is kept for 24 hours. A call
    /// with a new key past either limit runs nothing and is refused with
    /// <c>TRAX_IDEMPOTENCY_LIMIT</c>, carrying <c>extensions.limit</c>; a repeated key is still
    /// answered. No kept answer is dropped to make room, since its key would then run again. A
    /// host that registers its own <see cref="IContractIdempotencyStore"/> sets its own limits.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="perCaller"/> or <paramref name="total"/> is less than 1, or
    /// <paramref name="perCaller"/> is more than <paramref name="total"/>.
    /// </exception>
    public TraxGraphQLBuilder MaxIdempotentAnswers(int perCaller, int total)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(perCaller, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(total, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perCaller, total);
        MaxIdempotentAnswersPerCallerValue = perCaller;
        MaxIdempotentAnswersValue = total;
        return this;
    }

    /// <summary>
    /// Serves a GraphQL schema file another party wrote and owns, at its own path beside the trax
    /// schema, each of its root fields answered by one train, under every protection the trax
    /// schema has.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The file is served as written: its type and field names, its descriptions, and no type it
    /// does not declare. Startup refuses, naming each, a root field with no train, a train whose
    /// input or output does not fit its field (by name, nullability and shape), and a train with
    /// neither <c>[TraxAuthorize]</c> nor <c>[TraxAllowAnonymous]</c>. Each field runs its train
    /// through the mediator, so the train's rules apply and the run is recorded with its caller.
    /// </para>
    /// <para>
    /// The schema inherits the depth and cost limits, the operation cap, the introspection decision,
    /// the error filter, the GET rule, the socket origins, the socket interceptor and its re-check,
    /// and persisted operations (its documents under the id prefix <c>{name}:</c>), as this builder
    /// sets them; the contract's own builder overrides some, and its <c>AllowInlineOperations</c>
    /// lets its inline documents through where the host requires persisted operations. The endpoint policy is the one thing
    /// not inherited: <c>RequireAuthorization</c> on this builder gates the trax schema, and the
    /// contract's <c>RequireAuthorization</c> gates the contract, since a contract often has a field
    /// anyone may read. A caller refused for not being signed in is told so with the code
    /// <c>UNAUTHENTICATED</c>.
    /// </para>
    /// <para>
    /// <c>UseTraxGraphQL</c> maps the contract at its path, with the trax endpoint's gates.
    /// </para>
    /// </remarks>
    /// <param name="name">The schema's name, unique in the host; not <c>trax</c>.</param>
    /// <param name="configure">Names the file, the path and the train for each root field.</param>
    /// <example>
    /// <code>
    /// services.AddTraxGraphQL(graphql => graphql
    ///     .AddContractSchema("tracker", contract => contract
    ///         .FromFile("contracts/tracker.graphql")
    ///         .At("/tracker/graphql")
    ///         .Field("Query.item", f => f.Train&lt;IItemTrain&gt;())
    ///         .Field("Mutation.fileWork", f => f.Train&lt;IFileWorkTrain&gt;().Idempotent("input.idempotencyKey"))));
    /// </code>
    /// </example>
    public TraxGraphQLBuilder AddContractSchema(
        string name,
        Func<ContractSchemaBuilder, ContractSchemaBuilder> configure
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var contract = configure(new ContractSchemaBuilder(name));
        if (contract.Path is null)
            throw new InvalidOperationException(
                $"The contract schema '{name}' has no path: call At(\"/{name}/graphql\")."
            );

        Services.TryAddSingleton(TimeProvider.System);
        if (contract.InlineOperationsAllowed)
            Services.AddSingleton(new InlineOperationsSchema(name));
        Services.TryAddSingleton<IContractIdempotencyStore>(
            sp => new InMemoryContractIdempotencyStore(
                sp.GetRequiredService<TimeProvider>(),
                MaxIdempotentAnswersPerCallerValue,
                MaxIdempotentAnswersValue
            )
        );

        return AddBuiltSchema(
            name,
            contract.Path,
            (services, schema) =>
            {
                // Checked here, once every train AddTraxGraphQL can see is registered: the host
                // is refused before anything is served, naming every problem.
                var plan = ContractSchemaPlan.Check(
                    contract,
                    GraphQLServiceExtensions.DiscoverTrains(services)
                );
                ContractResolvers.Describe(schema, plan);
                schema.AddInMemorySubscriptions();
            },
            protections =>
                protections with
                {
                    MaxExecutionDepth =
                        contract.MaxExecutionDepthValue ?? protections.MaxExecutionDepth,
                    MaxOperationsPerRequest =
                        contract.MaxOperationsPerRequestValue
                        ?? protections.MaxOperationsPerRequest,
                    IntrospectionPredicate =
                        contract.IntrospectionPredicate ?? protections.IntrospectionPredicate,
                    AuthorizationRequired = contract.AuthorizationRequired,
                    AuthorizationPolicy = contract.AuthorizationPolicy,
                    UnauthenticatedCode = ContractResolvers.UnauthenticatedCode,
                    AuthorizeDirective = false,
                }
        );
    }
}
