using HotChocolate.CostAnalysis;
using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Http;
using Trax.Api.GraphQL.Filtering;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.GraphQL.Configuration;

/// <summary>
/// Holds the resolved configuration for the Trax GraphQL schema,
/// including discovered query model registrations.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/graphql-api/add-trax-graphql">SDK reference</seealso>
public sealed class GraphQLConfiguration : Hardening.ISchemaProtections
{
    /// <summary>
    /// Every entity discovered through <c>AddDbContext&lt;T&gt;()</c> that carries
    /// <c>[TraxQueryModel]</c>, one registration per entity. A consumer's own type module can read
    /// it to extend the generated query types.
    /// </summary>
    public IReadOnlyList<QueryModelRegistration> ModelRegistrations { get; }

    /// <summary>
    /// Additional HotChocolate <see cref="HotChocolate.Execution.Configuration.TypeModule"/> types
    /// registered by consumers via <c>AddTypeModule&lt;T&gt;()</c>.
    /// </summary>
    internal IReadOnlyList<Type> AdditionalTypeModules { get; }

    /// <summary>
    /// Additional HotChocolate type extension classes (e.g. <c>[ExtendObjectType]</c>)
    /// registered by consumers via <c>AddTypeExtension&lt;T&gt;()</c> or
    /// <c>AddTypeExtensions(assembly)</c>.
    /// </summary>
    internal IReadOnlyList<Type> AdditionalTypeExtensions { get; }

    /// <summary>
    /// Callbacks to apply arbitrary <see cref="IRequestExecutorBuilder"/> configuration
    /// registered by consumers via <c>ConfigureSchema()</c>.
    /// </summary>
    internal IReadOnlyList<Action<IRequestExecutorBuilder>> SchemaConfigurations { get; }

    /// <summary>
    /// The route prefix the last <c>UseTraxGraphQL</c> call mapped the endpoint at, or
    /// <see langword="null"/> before it is mapped. Trax.Api.Dashboard points its app at it.
    /// </summary>
    internal string? MappedRoutePrefix { get; set; }

    /// <summary>
    /// Whether <c>AddTraxGraphQL</c> built the trax schema. It is false only on a host whose
    /// builder has contract schemas and nothing the trax schema would serve; <c>UseTraxGraphQL</c>
    /// then maps no <c>/trax/graphql</c>.
    /// </summary>
    internal bool TraxSchemaServed { get; set; } = true;

    /// <summary>
    /// The path <c>UseTraxGraphQL</c> mapped each contract schema at, by schema name; empty until it runs. Read by the
    /// deploy export.
    /// </summary>
    internal SortedDictionary<string, string> MappedContractPaths { get; } =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The path <c>UseTraxApiDashboard</c> mapped the operations console at, or null when it is not served. Read by the
    /// deploy export.
    /// </summary>
    internal string? MappedConsolePath { get; set; }

    /// <summary>
    /// The documents the operations console sends, as Trax.Api.Dashboard reads them from the app
    /// it serves; empty until <c>UseTraxApiDashboard</c> maps it. A host that runs persisted
    /// operations registers them when it starts, so the console keeps working where document
    /// text is refused.
    /// </summary>
    internal IReadOnlyList<ConsoleDocumentText> ConsoleDocuments { get; set; } = [];

    /// <summary>
    /// Set once a host that runs persisted operations has read <see cref="ConsoleDocuments"/> for the last time, when
    /// it finishes starting. Documents handed over after that would never be registered, so Trax.Api.Dashboard
    /// refuses them.
    /// </summary>
    internal bool ConsoleDocumentsClosed { get; set; }

    /// <summary>
    /// The persisted id this node registered each console document under, by operation name;
    /// empty when the host runs no persisted operations. The dashboard hands it to the app, which
    /// then sends each document by its id.
    /// </summary>
    internal IReadOnlyDictionary<string, string> ConsoleDocumentIds { get; set; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Max GraphQL execution depth (default 15). Queries deeper than this are rejected
    /// during validation.
    /// </summary>
    public int MaxExecutionDepth { get; }

    /// <summary>
    /// Optional cost-analysis override. Applied after Trax defaults.
    /// </summary>
    internal Action<CostOptions>? CostOverride { get; }

    /// <summary>
    /// Predicate that gates introspection per request. Null → default
    /// (Development-only). Returns <see langword="true"/> to allow, <see langword="false"/> to deny.
    /// </summary>
    internal Predicate<HttpContext>? IntrospectionPredicate { get; }

    /// <summary>
    /// Maximum top-level GraphQL selections per request (default 50).
    /// </summary>
    public int MaxOperationsPerRequest { get; }

    /// <summary>
    /// Maximum operations one WebSocket connection runs at once (default 100).
    /// </summary>
    public int MaxOperationsPerConnection { get; internal init; } = 100;

    /// <summary>
    /// How long one WebSocket connection stays open before it is closed with Going Away (default
    /// one hour).
    /// </summary>
    public TimeSpan MaxConnectionLifetime { get; internal init; } =
        TraxCompositeSocketInterceptor.DefaultMaxConnectionLifetime;

    /// <summary>
    /// How often an API-key WebSocket connection's key is resolved again (default five minutes).
    /// </summary>
    public TimeSpan ConnectionCredentialRecheckInterval { get; internal init; } =
        TraxCompositeSocketInterceptor.DefaultCredentialRecheckInterval;

    /// <summary>
    /// How many rows into a paged query model a page may start, by <c>skip</c> or by cursor (default
    /// <see cref="TraxGraphQLBuilder.TraxGraphQLBuilder.DefaultMaxOffsetSkip"/>).
    /// </summary>
    public int MaxOffsetSkip { get; internal init; } =
        TraxGraphQLBuilder.TraxGraphQLBuilder.DefaultMaxOffsetSkip;

    /// <summary>
    /// True when <c>RequireAuthorization()</c> was called on the builder.
    /// Gates GraphQL execution (HTTP POST and GET-with-query); the schema download, the
    /// GraphQL IDE and introspection follow <see cref="IntrospectionPredicate"/> instead.
    /// </summary>
    internal bool AuthorizationRequired { get; }

    /// <summary>
    /// Authorization policy applied by the execution interceptor when
    /// <see cref="AuthorizationRequired"/> is true. <see langword="null"/> means
    /// "use the combined Trax auth policy" — every <c>AddTrax*Auth</c>
    /// registers its scheme into that policy.
    /// </summary>
    internal string? AuthorizationPolicy { get; }

    /// <summary>
    /// True when the consumer opted in via
    /// <c>TraxGraphQLBuilder.ExposeOperationQueries()</c>. When false the
    /// <c>operations</c> field is omitted from <c>RootQuery</c>.
    /// </summary>
    public bool OperationQueriesExposed { get; }

    /// <summary>
    /// True when the consumer opted in via
    /// <c>TraxGraphQLBuilder.ExposeOperationMutations()</c>. When false the
    /// <c>operations</c> field is omitted from <c>RootMutation</c>.
    /// </summary>
    public bool OperationMutationsExposed { get; }

    /// <summary>
    /// Every <c>[TraxAuthorize]</c> shape passed to
    /// <c>TraxGraphQLBuilder.GateOperations(...)</c> or
    /// <c>GateOperationsToAuthenticatedUsers()</c>. Empty when the namespace carries no gate of
    /// its own, which an exposed namespace may only when <see cref="AnonymousOperationsAllowed"/>.
    /// </summary>
    internal IReadOnlyList<TraxAuthorizeAttribute> OperationsAuthorizeAttributes { get; }

    /// <summary>
    /// True when the host called <c>TraxGraphQLBuilder.AllowAnonymousOperations()</c>: the
    /// operations namespace has no gate and any caller satisfies it. Nothing else grants the
    /// operations view without a declared gate.
    /// </summary>
    internal bool AnonymousOperationsAllowed { get; init; }

    /// <summary>
    /// Opt-in filter convention modules registered via
    /// <c>TraxGraphQLBuilder.ConfigureFiltering()</c>. Empty by default, in which case
    /// HotChocolate's stock filtering convention is used unchanged. When non-empty, each
    /// module is applied inside the <c>AddFiltering(convention =&gt; ...)</c> callback.
    /// </summary>
    internal IReadOnlyList<ITraxFilterModule> FilterModules { get; }

    /// <summary>
    /// Whether GraphQL queries are served over HTTP GET, set by
    /// <c>TraxGraphQLBuilder.AllowGetRequests()</c>. Off by default. See
    /// <c>docs/adr/0024-graphql-get-is-off-unless-the-host-opts-in.md</c>.
    /// </summary>
    internal bool GetRequestsAllowed { get; init; }

    /// <summary>
    /// The fields a feature package adds to both root types, the persisted-operation management
    /// fields. The root types are built for them, and the census reserves their names.
    /// </summary>
    internal IReadOnlySet<string> FeatureRootFields { get; init; } =
        new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether a feature package adds fields of its own to both root types.</summary>
    internal bool FeatureRootFieldsAdded => FeatureRootFields.Count > 0;

    /// <summary>
    /// Whether broadcast subscribers see the answers on <c>onJunctionEvent</c>, set by
    /// <c>TraxGraphQLBuilder.AllowJunctionAnswersForBroadcastSubscribers()</c>. Off by default.
    /// </summary>
    internal bool JunctionAnswersForBroadcastAllowed { get; init; }

    /// <summary>
    /// The trains <c>TraxGraphQLBuilder.AllowOutputForBroadcastSubscribers()</c> named, as the
    /// host wrote them. Outside the operations view a lifecycle event carries <c>output</c> only
    /// for these. <see cref="BroadcastOutputTrains"/> holds their canonical names.
    /// </summary>
    internal IReadOnlyList<Type> BroadcastOutputTrainTypes { get; init; } = [];

    /// <summary>
    /// The canonical names of <see cref="BroadcastOutputTrainTypes"/>, resolved against the
    /// registered trains while <c>AddTraxGraphQL</c> runs.
    /// </summary>
    internal IReadOnlySet<string> BroadcastOutputTrains { get; private set; } =
        new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Resolves <see cref="BroadcastOutputTrainTypes"/> to canonical train names, refusing a type
    /// that is not a registered <c>[TraxBroadcast]</c> train: the opt-in would otherwise do nothing
    /// and nobody would notice.
    /// </summary>
    internal void ResolveBroadcastOutputTrains(IReadOnlyList<TrainRegistration> registrations)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in BroadcastOutputTrainTypes)
        {
            var registration =
                registrations.FirstOrDefault(r =>
                    r.ServiceType == type || r.ImplementationType == type
                )
                ?? throw new InvalidOperationException(
                    $"AllowOutputForBroadcastSubscribers({type.FullName}) names a type that is not a "
                        + "registered train. Name the train's interface or class, and register it "
                        + "in AddTrax(...) before AddTraxGraphQL()."
                );
            if (!registration.IsBroadcastEnabled)
                throw new InvalidOperationException(
                    $"AllowOutputForBroadcastSubscribers({type.FullName}) names a train without "
                        + "[TraxBroadcast], so no subscriber outside the operations view receives "
                        + "its events and the call does nothing. Add [TraxBroadcast] to the train, "
                        + "or remove the call."
                );
            names.Add(registration.ServiceType.FullName.NotNull());
        }
        BroadcastOutputTrains = names;
    }

    /// <summary>
    /// The classes the query models reach through their properties that are not query models
    /// themselves, with the posture each declares. See <see cref="NavigationTargetPosture"/>.
    /// </summary>
    internal IReadOnlyList<NavigationTargetPosture> NavigationTargets { get; init; } = [];

    /// <summary>
    /// Origins set through <c>TraxGraphQLBuilder.AllowSocketOrigins()</c>, normalized, or
    /// <see langword="null"/> when the host's CORS default policy decides which origins may open a socket.
    /// </summary>
    internal IReadOnlyList<string>? SocketAllowedOrigins { get; init; }

    /// <summary>The schemas Trax builds beside the trax schema, each served at its own path.</summary>
    internal IReadOnlyList<Hardening.TraxBuiltSchema> BuiltSchemas { get; init; } = [];

    /// <summary>Each built schema's protections, by schema name, as <c>AddTraxGraphQL</c> worked them out.</summary>
    internal Dictionary<string, Hardening.ISchemaProtections> BuiltSchemaProtections { get; } =
        new(StringComparer.Ordinal);

    /// <summary>What a feature package adds to every schema Trax builds.</summary>
    internal IReadOnlyList<
        Action<IRequestExecutorBuilder>
    > EverySchemaConfigurations { get; init; } = [];

    /// <summary>
    /// The enums <c>ShareEnumWithMachines</c> named: a field outside the machines root may carry them although a served
    /// machine spells them as the server stores them.
    /// </summary>
    internal IReadOnlySet<Type> MachineSpelledEnums { get; init; } = new HashSet<Type>();

    /// <summary>
    /// Creates the configuration. <see cref="Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder.TraxGraphQLBuilder"/>
    /// builds it from the builder calls; hosts receive it from DI rather than constructing it.
    /// </summary>
    /// <param name="modelRegistrations">The discovered <c>[TraxQueryModel]</c> entities.</param>
    /// <param name="additionalTypeModules">Type module types added with <c>AddTypeModule&lt;T&gt;()</c>.</param>
    /// <param name="schemaConfigurations">Callbacks added with <c>ConfigureSchema()</c>, applied to the request executor builder.</param>
    /// <param name="additionalTypeExtensions">Type extension types added with <c>AddTypeExtension&lt;T&gt;()</c> or <c>AddTypeExtensions(assembly)</c>.</param>
    /// <param name="maxExecutionDepth">The deepest query accepted; deeper queries fail validation.</param>
    /// <param name="costOverride">An optional cost-analysis override, applied after the Trax defaults.</param>
    /// <param name="introspectionPredicate">Decides per request whether introspection is allowed; <see langword="null"/> allows it in Development only.</param>
    /// <param name="maxOperationsPerRequest">The most top-level selections one request may carry.</param>
    /// <param name="authorizationRequired">Whether <c>RequireAuthorization()</c> was called, so every execution needs an authorized caller.</param>
    /// <param name="authorizationPolicy">The policy that gate applies, or <see langword="null"/> for the combined Trax auth policy.</param>
    /// <param name="operationQueriesExposed">Whether the <c>operations</c> query namespace is in the schema.</param>
    /// <param name="operationMutationsExposed">Whether the <c>operations</c> mutation namespace is in the schema.</param>
    /// <param name="filterModules">Filter convention modules added with <c>ConfigureFiltering()</c>; <see langword="null"/> for none.</param>
    /// <param name="operationsAuthorizeAttributes">The authorization shapes that gate the <c>operations</c> namespace; <see langword="null"/> for no namespace gate of its own.</param>
    internal GraphQLConfiguration(
        IReadOnlyList<QueryModelRegistration> modelRegistrations,
        IReadOnlyList<Type> additionalTypeModules,
        IReadOnlyList<Action<IRequestExecutorBuilder>> schemaConfigurations,
        IReadOnlyList<Type> additionalTypeExtensions,
        int maxExecutionDepth = 15,
        Action<CostOptions>? costOverride = null,
        Predicate<HttpContext>? introspectionPredicate = null,
        int maxOperationsPerRequest = 50,
        bool authorizationRequired = false,
        string? authorizationPolicy = null,
        bool operationQueriesExposed = false,
        bool operationMutationsExposed = false,
        IReadOnlyList<ITraxFilterModule>? filterModules = null,
        IReadOnlyList<TraxAuthorizeAttribute>? operationsAuthorizeAttributes = null
    )
    {
        ModelRegistrations = modelRegistrations;
        AdditionalTypeModules = additionalTypeModules;
        SchemaConfigurations = schemaConfigurations;
        AdditionalTypeExtensions = additionalTypeExtensions;
        MaxExecutionDepth = maxExecutionDepth;
        CostOverride = costOverride;
        IntrospectionPredicate = introspectionPredicate;
        MaxOperationsPerRequest = maxOperationsPerRequest;
        AuthorizationRequired = authorizationRequired;
        AuthorizationPolicy = authorizationPolicy;
        OperationQueriesExposed = operationQueriesExposed;
        OperationMutationsExposed = operationMutationsExposed;
        FilterModules = filterModules ?? [];
        OperationsAuthorizeAttributes = operationsAuthorizeAttributes ?? [];
    }

    int Hardening.ISchemaProtections.MaxExecutionDepth => MaxExecutionDepth;

    Action<CostOptions>? Hardening.ISchemaProtections.CostOverride => CostOverride;

    Predicate<HttpContext>? Hardening.ISchemaProtections.IntrospectionPredicate =>
        IntrospectionPredicate;

    int Hardening.ISchemaProtections.MaxOperationsPerRequest => MaxOperationsPerRequest;

    int Hardening.ISchemaProtections.MaxOperationsPerConnection => MaxOperationsPerConnection;

    TimeSpan Hardening.ISchemaProtections.MaxConnectionLifetime => MaxConnectionLifetime;

    TimeSpan Hardening.ISchemaProtections.ConnectionCredentialRecheckInterval =>
        ConnectionCredentialRecheckInterval;

    bool Hardening.ISchemaProtections.AuthorizationRequired => AuthorizationRequired;

    string? Hardening.ISchemaProtections.AuthorizationPolicy => AuthorizationPolicy;

    bool Hardening.ISchemaProtections.GetRequestsAllowed => GetRequestsAllowed;

    IReadOnlyList<string>? Hardening.ISchemaProtections.SocketAllowedOrigins =>
        SocketAllowedOrigins;
}
