using System.Reflection;
using ChilliCream.Nitro.App;
using HotChocolate.AspNetCore;
using HotChocolate.Data;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using HotChocolate.Types;
using HotChocolate.Validation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Authorization;
using Trax.Api.GraphQL.Configuration;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.Errors;
using Trax.Api.GraphQL.Filtering.ListElements;
using Trax.Api.GraphQL.Hardening;
using Trax.Api.GraphQL.Hooks;
using Trax.Api.GraphQL.Introspection;
using Trax.Api.GraphQL.Mutations;
using Trax.Api.GraphQL.Projection;
using Trax.Api.GraphQL.Queries;
using Trax.Api.GraphQL.Sinks;
using Trax.Api.GraphQL.Startup;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Api.GraphQL.TypeModules;
using Trax.Api.GraphQL.Types;
using Trax.Api.GraphQL.Validation;
using Trax.Api.Services.BulkOperations;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Services.ChangeSignal;
using Trax.Effect.Services.TrainEventBroadcaster;
using Trax.Effect.Services.TrainLifecycleHookFactory;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Scheduler.Services.DeadLetterRequeue;
using Trax.Scheduler.Services.Effects;
using Trax.StateMachine.Persistence;

namespace Trax.Api.GraphQL.Extensions;

/// <summary>
/// Registers and maps the Trax GraphQL API. Call <c>AddTraxGraphQL</c> on the service collection
/// after <c>AddTrax(...)</c>, then <c>UseTraxGraphQL</c> on the application to map the endpoint.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/graphql-api/add-trax-graphql">SDK reference</seealso>
public static class GraphQLServiceExtensions
{
    private const string SchemaName = TraxSchemaHardening.TraxSchemaName;

    /// <summary>
    /// Cached open-generic <c>SchemaRequestExecutorBuilderExtensions.AddTypeModule&lt;T&gt;</c>
    /// method for registering consumer-provided TypeModules at runtime.
    /// </summary>
    private static readonly MethodInfo AddTypeModuleMethod =
        typeof(SchemaRequestExecutorBuilderExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m =>
                string.Equals(m.Name, "AddTypeModule", StringComparison.Ordinal)
                && m.IsGenericMethodDefinition
                && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == typeof(IRequestExecutorBuilder)
            );

    /// <summary>
    /// Cached open-generic <c>SchemaRequestExecutorBuilderExtensions.AddTypeExtension&lt;T&gt;</c>
    /// method for registering consumer-provided type extensions at runtime.
    /// </summary>
    private static readonly MethodInfo AddTypeExtensionMethod =
        typeof(SchemaRequestExecutorBuilderExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m =>
                string.Equals(m.Name, "AddTypeExtension", StringComparison.Ordinal)
                && m.IsGenericMethodDefinition
                && m.GetGenericArguments().Length == 1
                && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == typeof(IRequestExecutorBuilder)
            );

    /// <summary>
    /// Registers the Trax GraphQL schema on a named HotChocolate server ("trax")
    /// with support for configuring DbContext-based model queries.
    /// </summary>
    /// <remarks>
    /// Requires <c>services.AddTrax(trax => ...)</c> to have been called first; otherwise this
    /// throws <see cref="InvalidOperationException"/>. The trains it exposes are the ones
    /// registered by <c>AddMediator(...)</c> inside <c>AddTrax</c>. Pair it with
    /// <see cref="UseTraxGraphQL(WebApplication, string, Action{IEndpointConventionBuilder}?)"/> on the
    /// built app, which maps the endpoint (at <c>/trax/graphql</c> by default). It also calls
    /// <see cref="Trax.Api.Extensions.ApiServiceExtensions.AddTraxApi"/>, so do not call that separately.
    /// <para>
    /// A host whose builder has contract schemas (<c>AddContractSchema</c>) and nothing the trax
    /// schema would serve (no <c>[TraxQuery]</c>, <c>[TraxMutation]</c> or <c>[TraxBroadcast]</c>
    /// train, machine, view, query model, operations namespace or type module) builds no trax
    /// schema, and <c>UseTraxGraphQL</c> maps only the contracts. A host with no query but
    /// something else for the trax schema is refused at startup.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// services.AddTraxGraphQL(graphql => graphql
    ///     .AddDbContext&lt;GameDbContext&gt;());
    /// </code>
    /// </example>
    public static IServiceCollection AddTraxGraphQL(
        this IServiceCollection services,
        Func<TraxGraphQLBuilder, TraxGraphQLBuilder> configure
    )
    {
        if (!services.Any(sd => sd.ServiceType == typeof(TraxMarker)))
            throw new InvalidOperationException(
                "AddTraxGraphQL() requires AddTrax() to be called first. "
                    + "Call services.AddTrax(trax => ...) before services.AddTraxGraphQL(). See "
                    + "https://traxsharp.net/docs/cross-cutting/troubleshooting#addtraxgraphql-requires-addtrax-to-be-called-first"
            );

        var builder = new TraxGraphQLBuilder(services);
        configure(builder);
        var config = builder.Build();
        services.AddSingleton(config);

        AddHostingServices(services);

        var surfaces = DiscoverSurfaces(services, config);

        AddRegistrationOrderValidators(
            services,
            surfaces.TrainRegistrations,
            surfaces.StateMachineOptions,
            surfaces.MachinesExposed,
            surfaces.ViewsExposed
        );

        AddApiServices(services);
        AddOperationsServices(services, config);

        config.TraxSchemaServed = ServesTraxSchema(config, surfaces);
        if (!config.TraxSchemaServed)
        {
            // Only contract schemas: no trax schema, so none of its startup checks, but every
            // train a contract runs still names only policies that exist.
            services.AddHostedService<TrainAuthorizationPolicyValidator>();
            AddBuiltSchemas(services, traxSchema: null, config);
            return services;
        }

        var graphqlBuilder = AddSchemaTypes(services, HasMutationRoot(config, surfaces));
        AddViewsAndMachinesRoots(
            services,
            graphqlBuilder,
            config,
            surfaces.TrainRegistrations,
            surfaces.MachinesExposed,
            surfaces.ViewsExposed
        );
        AddOperationsRoots(services, graphqlBuilder, config);
        AddAuthorizationWiring(services, graphqlBuilder, config);
        AddQueryModels(services, graphqlBuilder, config);
        AddConsumerSchemaExtensions(services, graphqlBuilder, config);
        AddSchemaCensusAndEventHandlers(services, graphqlBuilder, config, surfaces.NameCensus);
        AddBuiltSchemas(services, graphqlBuilder, config);

        return services;
    }

    /// <summary>
    /// Adds every schema Trax builds beside the trax schema, each under the trax schema's
    /// protections as its own builder changed them, and runs what a feature package adds to every
    /// schema on all of them.
    /// </summary>
    private static void AddBuiltSchemas(
        IServiceCollection services,
        IRequestExecutorBuilder? traxSchema,
        GraphQLConfiguration config
    )
    {
        if (traxSchema is not null)
            foreach (var configure in config.EverySchemaConfigurations)
                configure(traxSchema);

        foreach (var built in config.BuiltSchemas)
        {
            var schema = services.AddGraphQLServer(built.Name);
            built.Describe(services, schema);
            var protections = built.Protect(SchemaProtections.From(config));
            config.BuiltSchemaProtections[built.Name] = protections;
            TraxSchemaHardening.Apply(services, schema, protections);
            foreach (var configure in config.EverySchemaConfigurations)
                configure(schema);
        }
    }

    /// <summary>
    /// What <c>AddTraxGraphQL</c> found registered before it: the trains, the machines and the
    /// views it serves, and the census of the names they claim.
    /// </summary>
    private sealed record DiscoveredSurfaces(
        IReadOnlyList<TrainRegistration> TrainRegistrations,
        bool HasTrainQueries,
        bool HasTrainMutations,
        StateMachineOptions? StateMachineOptions,
        bool MachinesExposed,
        bool ViewsExposed,
        SchemaNameCensus NameCensus
    );

    /// <summary>
    /// Reads the trains, machines and views registered so far, checks the trains' authorization
    /// posture, and takes the census of the names they claim.
    /// </summary>
    private static DiscoveredSurfaces DiscoverSurfaces(
        IServiceCollection services,
        GraphQLConfiguration config
    )
    {
        // Detect train queries/mutations registered before us so we can decide whether
        // RootQuery / RootMutation will have any fields by the time HotChocolate builds
        // the schema. A train registered AFTER AddTraxGraphQL is not seen here, and
        // TrainRegistrationOrderValidator refuses the host naming it.
        // Honor a pre-registered ITrainDiscoveryService when present (test setups
        // substitute a mock), otherwise scan the live ServiceCollection ourselves.
        var trainRegistrations = ResolveTrainDiscoveryService(services).DiscoverTrains();
        var hasTrainQueries = trainRegistrations.Any(r => r.IsQuery);
        var hasTrainMutations = trainRegistrations.Any(r => r.IsMutation);

        // Fail fast (before any HotChocolate wiring) when an exposed train has not declared
        // its authorization posture. Runs against the same rule as the query-model side.
        ValidateTrainExposureAuthorization(trainRegistrations, config.AuthorizationRequired);
        config.ResolveBroadcastOutputTrains(trainRegistrations);
        var trainNames = TrainTypeModule.AssignTrainNames(trainRegistrations);

        // Every field Trax places on its root and namespace types, and every type it generates,
        // claimed by exactly one surface: two that claim the same name refuse the host here,
        // naming both, rather than HotChocolate merging them into one.
        // The machines a host serves through the machines root: AddStateMachines registered its
        // options before this call, as AddTrax must come first.
        var stateMachineOptions =
            services
                .LastOrDefault(sd => sd.ServiceType == typeof(StateMachineOptions))
                ?.ImplementationInstance as StateMachineOptions;
        // The marked machines registered so far, by their type or as an instance, as the trains
        // above are read from the collection. One registered later or through a factory is found
        // when the container is built: served if the root is there, refused below if it is not.
        var machinesExposed =
            stateMachineOptions is not null && StateMachineOptions.ServedIn(services).Count > 0;
        // The views root: a host that serves machines from features registers their views before this call.
        var viewsExposed = services.Any(sd =>
            sd.ServiceType == typeof(Trax.StateMachine.Persistence.FromIr.MachineViewCatalog)
        );

        var nameCensus = SchemaNameCensus.Take(
            config,
            trainRegistrations,
            trainNames,
            machinesExposed,
            viewsExposed
        );

        return new DiscoveredSurfaces(
            trainRegistrations,
            hasTrainQueries,
            hasTrainMutations,
            stateMachineOptions,
            machinesExposed,
            viewsExposed,
            nameCensus
        );
    }

    /// <summary>
    /// Whether the host builds the trax schema: yes when its root Query type has a field; no when
    /// the builder has contract schemas and nothing at all for the trax schema; otherwise the host
    /// is refused, as its root Query type would be empty.
    /// </summary>
    private static bool ServesTraxSchema(GraphQLConfiguration config, DiscoveredSurfaces surfaces)
    {
        var hasQueryRoot =
            config.OperationQueriesExposed
            || surfaces.HasTrainQueries
            || config.ModelRegistrations.Count > 0
            || surfaces.MachinesExposed
            || config.FeatureRootFieldsAdded;
        if (hasQueryRoot)
            return true;

        if (config.BuiltSchemas.Count > 0 && !HasAnythingForTraxSchema(config, surfaces))
            return false;

        throw new InvalidOperationException(
            "AddTraxGraphQL() found no GraphQL queries to expose. The root Query type "
                + "would be empty and HotChocolate would fail to build the schema. "
                + "Either register at least one [TraxQuery] train, register a "
                + "DbContext via AddDbContext<T>() with [TraxQueryModel] entities, or "
                + "call ExposeOperationQueries() on the builder to expose the "
                + "predefined operations namespace."
        );
    }

    /// <summary>
    /// Whether anything but a query would be served on the trax schema: a mutation, a view, a
    /// <c>[TraxBroadcast]</c> train's stream, or a type module, extension or <c>ConfigureSchema</c>
    /// callback of the host's. A host with one of them and no query is refused rather than have it
    /// silently not applied.
    /// </summary>
    private static bool HasAnythingForTraxSchema(
        GraphQLConfiguration config,
        DiscoveredSurfaces surfaces
    ) =>
        HasMutationRoot(config, surfaces)
        || surfaces.ViewsExposed
        || surfaces.TrainRegistrations.Any(r => r.IsBroadcastEnabled)
        || config.AdditionalTypeModules.Count > 0
        || config.AdditionalTypeExtensions.Count > 0
        || config.SchemaConfigurations.Count > 0;

    /// <summary>Whether the trax schema has a root Mutation type.</summary>
    private static bool HasMutationRoot(GraphQLConfiguration config, DiscoveredSurfaces surfaces) =>
        config.OperationMutationsExposed
        || surfaces.HasTrainMutations
        || surfaces.MachinesExposed
        || config.FeatureRootFieldsAdded;

    /// <summary>
    /// Registers the startup filter that puts the WebSocket middleware first, and what the host
    /// serves for a deploy export.
    /// </summary>
    private static void AddHostingServices(IServiceCollection services)
    {
        // Ensure the WebSocket upgrade middleware sits at the front of the
        // pipeline so subscriptions can always upgrade, no matter where the host
        // places UseTraxGraphQL() relative to other endpoint middleware (the
        // dashboard's Blazor endpoints, an explicit UseEndpoints, etc.). See
        // WebSocketsStartupFilter for the failure mode this prevents.
        services.TryAddEnumerable(
            ServiceDescriptor.Transient<IStartupFilter, WebSocketsStartupFilter>()
        );

        // What the host serves, for a process started with --trax-export-deploy (TraxDeployExport).
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                Trax.Effect.Configuration.Deploy.IDeployManifestSource,
                Deploy.ApiDeployManifestSource
            >()
        );
    }

    /// <summary>
    /// Refuses the host, naming it, when a train, machine or view is registered after
    /// <c>AddTraxGraphQL</c> could see it, and reports queue-capable mutations once at startup.
    /// </summary>
    private static void AddRegistrationOrderValidators(
        IServiceCollection services,
        IReadOnlyList<TrainRegistration> trainRegistrations,
        StateMachineOptions? stateMachineOptions,
        bool machinesExposed,
        bool viewsExposed
    )
    {
        // A train registered after this call skipped the checks above. Refuse the host, naming it,
        // rather than leave its field silently missing.
        var seenTrains = trainRegistrations.Select(r => r.ServiceType).ToHashSet();
        services.AddHostedService(sp => new TrainRegistrationOrderValidator(
            seenTrains,
            sp.GetRequiredService<ITrainDiscoveryService>()
        ));

        // A marked machine AddTraxGraphQL could not see, when it saw none, would be left without
        // the machines root. Refuse the host, naming it.
        if (stateMachineOptions is not null && !machinesExposed)
            services.AddHostedService(sp => new MachineRegistrationOrderValidator(
                sp.GetServices<IMachine>()
            ));

        // Views AddTraxGraphQL could not see would be left without the views root. Refuse the host, naming them.
        if (!viewsExposed)
            services.AddHostedService(sp => new ViewRegistrationOrderValidator(
                sp.GetService<Trax.StateMachine.Persistence.FromIr.MachineViewCatalog>()
            ));

        // A train mutation that can queue, on a host whose store is in memory, is refused per
        // request; this names them once at startup (docs/adr/0038).
        var queueCapableMutations = trainRegistrations
            .Where(r => r.IsMutation && r.GraphQLOperations.HasFlag(GraphQLOperation.Queue))
            .Select(r => r.ServiceType.FullName ?? r.ServiceType.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        services.AddHostedService(sp => new QueueDispatchReporter(
            queueCapableMutations,
            sp,
            sp.GetRequiredService<ILogger<QueueDispatchReporter>>()
        ));
    }

    /// <summary>
    /// Registers the API services, the type modules, the background job lists and the lifecycle
    /// hooks the GraphQL surface needs.
    /// </summary>
    private static void AddApiServices(IServiceCollection services)
    {
        services.AddTraxApi();
        // The key a user's machine instances are stored under: the request's principal id. A host
        // that maps its callers otherwise registers its own, before or after this call.
        services.AddHttpContextAccessor();
        services.TryAddScoped<ISnapshotPrincipal, RequestSnapshotPrincipal>();
        services.AddSingleton<TrainTypeModule>();
        services.AddSingleton<RunProgressTypeModule>();
        services.TryAddSingleton<RunProgressAccess>();
        services.TryAddSingleton<RunProgressLimits>();

        // requeueAllDeadLetters runs its fold in the scheduler's job list, in the background,
        // stopped only by the host shutting down; AddScheduler registers the same one, so the
        // dashboard's Requeue All and this surface share it. See
        // docs/adr/0036-requeue-all-runs-in-the-background-and-returns-a-handle.md.
        services.TryAddSingleton<IDeadLetterRequeueJobs, DeadLetterRequeueJobs>();
        // startBulkOperation runs its batches in this node's list, in the background, stopped only
        // by the host shutting down. See
        // docs/adr/0045-a-bulk-operation-applies-to-a-confirmed-snapshot-of-a-filter.md.
        services.TryAddSingleton<BulkOperationJobs>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<GraphQLSubscriptionHook>();
        services
            .AddSingleton<LifecycleHookFactory<GraphQLSubscriptionHook>>()
            .AddSingleton<ITrainLifecycleHookFactory>(sp =>
                sp.GetRequiredService<LifecycleHookFactory<GraphQLSubscriptionHook>>()
            );

        // Who may receive what from the subscriptions; see LifecycleSubscriptionAccess. It
        // evaluates policies with ASP.NET Core's IAuthorizationService, which needs logging.
        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<LifecycleSubscriptionAccess>();

        // Deliver coalesced change signals to the local onDataChanged subscription. The change-
        // signal pipeline itself is registered by AddTrax(); this is the in-process delivery sink.
        services.AddSingleton<IChangeSignalSink, TopicEventSenderChangeSink>();
    }

    /// <summary>
    /// Registers the lifecycle stream options, and the startup check that the operations surface
    /// has its backing services when it is exposed.
    /// </summary>
    private static void AddOperationsServices(
        IServiceCollection services,
        GraphQLConfiguration config
    )
    {
        // Exposing the operations (admin) surface means this host is an admin dashboard, which
        // should observe every train's lifecycle — not the per-train [TraxBroadcast] opt-in that
        // curates user-facing subscriptions. So the lifecycle hooks stream all trains here.
        var operationsExposed = config.OperationQueriesExposed || config.OperationMutationsExposed;
        services.AddSingleton(
            new TrainLifecycleStreamOptions
            {
                StreamAllTrains = operationsExposed,
                IncludeJunctionAnswersForBroadcastSubscribers =
                    config.JunctionAnswersForBroadcastAllowed,
            }
        );
        services.AddSingleton<LifecycleStreamRule>();

        // Fail fast at startup if the operations surface is exposed without its backing services,
        // instead of masking a runtime "Unexpected Execution Error" per request.
        if (operationsExposed)
        {
            // The effects reads and writes go through the service the dashboard calls. AddScheduler
            // registers it; an API-only host that registers IOperationsService by hand gets the same
            // implementation here. Either way the one resolved is EffectSettingsService unless the
            // host registers its own, so the order of the two calls changes nothing.
            services.TryAddScoped<IEffectSettingsService, EffectSettingsService>();

            var mutationsExposed = config.OperationMutationsExposed;
            services.AddHostedService(sp => new TraxOperationsServiceValidator(
                sp.GetRequiredService<IServiceProviderIsService>(),
                mutationsExposed
            ));
        }
    }

    /// <summary>
    /// Adds the named schema with its root, subscription and lifecycle types, its error filter and
    /// its in-memory subscriptions.
    /// </summary>
    private static IRequestExecutorBuilder AddSchemaTypes(
        IServiceCollection services,
        bool hasMutationRoot
    )
    {
        var graphqlBuilder = services.AddGraphQLServer(SchemaName);

        graphqlBuilder.AddQueryType<RootQuery>();

        if (hasMutationRoot)
            graphqlBuilder.AddMutationType<RootMutation>();

        graphqlBuilder
            .AddSubscriptionType<LifecycleSubscriptions>()
            .AddType<TrainLifecycleEventType>()
            .AddType<JunctionEventGraphType>()
            .AddType<JunctionStepGraphType>()
            .AddTypeModule<TrainTypeModule>()
            // runProgress, on a host where a train lets its starter follow it; it adds nothing otherwise.
            .AddTypeModule<RunProgressTypeModule>()
            .AddInMemorySubscriptions();
        return graphqlBuilder;
    }

    /// <summary>Adds the views root and the machines root, each when the host serves it.</summary>
    private static void AddViewsAndMachinesRoots(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config,
        IReadOnlyList<TrainRegistration> trainRegistrations,
        bool machinesExposed,
        bool viewsExposed
    )
    {
        // The views root: one query field per view, each read only by its readers.
        if (viewsExposed)
        {
            services.AddSingleton<MachineViewTypeModule>();
            graphqlBuilder.AddTypeModule<MachineViewTypeModule>();
        }

        // The machines root: each machine the host exposes, served through its own typed operations.
        if (machinesExposed)
        {
            services.AddSingleton<MachineTypeModule>();
            // The other surfaces an enum a machine respells could reach: a train's input or output, a query model.
            services.AddSingleton(
                new MachineEnumNeighbours(
                    [
                        .. trainRegistrations
                            .Where(t => t.IsQuery || t.IsMutation)
                            .SelectMany(t =>
                                new[] { t.InputType, t.OutputType }.Select(root =>
                                    ($"the train '{t.ServiceType.FullName}'", root)
                                )
                            ),
                        .. config.ModelRegistrations.Select(r =>
                            ($"the query model '{r.EntityType.FullName}'", r.EntityType)
                        ),
                    ],
                    config.MachineSpelledEnums
                )
            );
            services.AddHostedService(sp => new MachineSurfacePersistedOperationsValidator(
                sp.GetRequiredService<IServiceProviderIsService>(),
                MachineSurface
                    .Exposed(sp.GetServices<IMachine>(), sp.GetService<StateMachineOptions>())
                    .Select(m => m.Name)
                    .ToList()
            ));
            services.TryAddScoped<MachineReadGate>();
            services.TryAddSingleton<MachineWatchLimits>();
            graphqlBuilder.AddTypeModule<MachineTypeModule>();
            graphqlBuilder.ConfigureSchema(
                (sp, schema) =>
                {
                    var root = sp.GetRootServiceProvider();
                    schema.TryAddTypeInterceptor(new MachineEnumBindingInterceptor());
                    schema.TryAddTypeInterceptor(
                        new MachineEnumSharingInterceptor(config.MachineSpelledEnums)
                    );
                    schema.TryAddTypeInterceptor(new MachinePushFieldCollisionInterceptor());
                    schema.TryAddTypeInterceptor(
                        new MachineJsonNamingInterceptor(
                            root.GetServices<IMachine>(),
                            root.GetService<StateMachineOptions>()
                        )
                    );
                }
            );
        }
    }

    /// <summary>Adds the operations query and mutation namespaces, each when exposed.</summary>
    private static void AddOperationsRoots(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config
    )
    {
        if (config.OperationQueriesExposed)
        {
            graphqlBuilder.AddType(new ObjectType<OperationsQueries>());
            graphqlBuilder.AddType(new ObjectType<DeadLetterQueries>());
            graphqlBuilder.AddType(new ObjectType<WorkQueueQueries>());
            graphqlBuilder.AddType(new ObjectType<ManifestGroupQueries>());
            graphqlBuilder.AddType(new ObjectType<LogQueries>());
            graphqlBuilder.AddType(new ObjectType<MetricsQueries>());
            graphqlBuilder.AddType(new ObjectType<ConfigQueries>());
            graphqlBuilder.AddType<RunGraphType>();
            graphqlBuilder.AddType<TrainInfoType>();
            // When each manifest runs next, batched per request.
            services.AddDataLoader<ManifestUpcomingRunsLoader>();
            graphqlBuilder.AddTypeExtension(ManifestScheduleFields.Summary());
            graphqlBuilder.AddTypeExtension(ManifestScheduleFields.Detail());
            // The operator's live feed of state-machine instances, behind the operations gate.
            graphqlBuilder.AddTypeExtension(MachineInstanceFeed.Extension());
            // An instance's history, a field of the instance its lookup returns.
            graphqlBuilder.AddTypeExtension(MachineInstanceTransitionsField.Extension());
            graphqlBuilder.AddTypeExtension(
                new ObjectTypeExtension(d =>
                {
                    d.Name("RootQuery");
                    var operations = NamespaceField
                        .Mark(d.Field("operations"))
                        .Type<ObjectType<OperationsQueries>>()
                        .Resolve(_ => new OperationsQueries());
                    AuthorizeDirectives.Apply(operations, config.OperationsAuthorizeAttributes);
                })
            );
        }

        if (config.OperationMutationsExposed)
        {
            graphqlBuilder.AddType(new ObjectType<OperationsMutations>());
            graphqlBuilder.AddType(new ObjectType<DeadLetterMutations>());
            graphqlBuilder.AddType(new ObjectType<WorkQueueMutations>());
            graphqlBuilder.AddType(new ObjectType<ManifestGroupMutations>());
            graphqlBuilder.AddType(new ObjectType<ConfigMutations>());
            graphqlBuilder.AddTypeExtension(
                new ObjectTypeExtension(d =>
                {
                    d.Name("RootMutation");
                    var operations = NamespaceField
                        .Mark(d.Field("operations"))
                        .Type<ObjectType<OperationsMutations>>()
                        .Resolve(_ => new OperationsMutations());
                    AuthorizeDirectives.Apply(operations, config.OperationsAuthorizeAttributes);
                })
            );
        }
    }

    /// <summary>
    /// Wires the @authorize handler, the hardening defaults and the HTTP interceptor that
    /// establishes the caller.
    /// </summary>
    private static void AddAuthorizationWiring(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config
    )
    {
        // Every protection the trax schema has comes from the one hardening step every schema
        // Trax builds goes through: the @authorize handler, the limits, the introspection gate,
        // the error filter, the endpoint policy, the transport rules and the socket interceptor.
        TraxSchemaHardening.Apply(services, graphqlBuilder, config);

        // At most one machine write per operation: the fields under a namespace resolve in
        // parallel, so two events in one operation would race on the instance.
        graphqlBuilder.AddValidationRule((_, _) => new MachineEventCountValidatorRule());

        // The machines root and the operations fields read the configuration from the schema's
        // services.
        graphqlBuilder.BridgeApplicationService<GraphQLConfiguration>();
    }

    /// <summary>
    /// Adds the query models, their authorization validators, the discover namespace and their
    /// filtering, sorting and projection, when the host registered any.
    /// </summary>
    private static void AddQueryModels(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config
    )
    {
        if (config.ModelRegistrations.Count > 0)
        {
            services.AddSingleton<QueryModelTypeModule>();
            graphqlBuilder.AddTypeModule<QueryModelTypeModule>();

            var hasGated = config.ModelRegistrations.Any(r => r.AuthorizeAttributes.Count > 0);
            var hasAnonymous = config.ModelRegistrations.Any(r => r.AllowAnonymous);

            if (hasGated || config.NavigationTargets.Any(t => t.IsGated))
                services.AddHostedService<QueryModelAuthorizationValidator>();

            // Schema validator covers both positive (gated has @authorize) and
            // inverse ([TraxAllowAnonymous] has no @authorize) invariants. Run
            // it whenever either flavor of entity is present so a stray
            // ConfigureSchema callback can be caught at host start in either
            // direction.
            if (hasGated || hasAnonymous)
            {
                services.AddHostedService<QueryModelAuthorizationSchemaValidator>();
            }

            // Every entity a query model reaches, through its type or its filter and sort
            // inputs, declares its posture; a declared [TraxAuthorize] gates the inferred type.
            services.AddHostedService<QueryModelReachValidator>();
            if (config.NavigationTargets.Any(t => t.IsGated))
                graphqlBuilder.TryAddTypeInterceptor(
                    new NavigationTargetPostureInterceptor(config)
                );

            // Register DiscoverQueries base type and discover field on RootQuery.
            // TrainTypeModule will skip creating these when it detects model registrations.
            graphqlBuilder.AddType(new ObjectType<DiscoverQueries>());
            graphqlBuilder.AddTypeExtension(
                new ObjectTypeExtension(d =>
                {
                    d.Name("RootQuery");
                    NamespaceField
                        .Mark(d.Field("discover"))
                        .Type<ObjectType<DiscoverQueries>>()
                        .Resolve(_ => new DiscoverQueries());
                })
            );

            AddQueryModelDataConventions(services, graphqlBuilder, config);
        }
    }

    /// <summary>The filtering, sorting and projection conventions the query models opted into.</summary>
    private static void AddQueryModelDataConventions(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config
    )
    {
        if (config.ModelRegistrations.Any(r => r.Attribute.Filtering))
        {
            // Scalar collection properties need their element filter input restricted:
            // `some/all/none: { neq: ... }` lowers to Any(x => x != value) over a
            // primitive collection, which no EF Core provider can translate, so it
            // passes validation and throws at execution. See ListElementFilterBinding.
            var listElementBindings = ListElementFilterBinding.Discover(
                config
                    .ModelRegistrations.Where(r => r.Attribute.Filtering)
                    .Select(r => r.EntityType)
            );

            if (listElementBindings.Count > 0)
            {
                // Whether a scalar collection is GIN-indexed decides which operator
                // Npgsql emits for a membership filter, and nothing in the schema or
                // the response reveals the answer. Say so at startup.
                services.AddHostedService<QueryModelScalarCollectionIndexValidator>();
            }

            // Supplying a configure action replaces HotChocolate's default convention
            // wiring, so re-establish the stock operations and queryable provider before
            // layering Trax's bindings and the opt-in modules on top.
            graphqlBuilder.AddFiltering(convention =>
            {
                convention.AddDefaults();
                BindQueryModelFilterTypes(convention, config);
                ListElementFilterBinding.Apply(convention, listElementBindings);
                foreach (var module in config.FilterModules)
                    module.Apply(convention);
            });
        }

        if (config.ModelRegistrations.Any(r => r.Attribute.Sorting))
            graphqlBuilder.AddSorting(convention =>
            {
                convention.AddDefaults();
                BindQueryModelSortTypes(convention, config);
            });

        if (config.ModelRegistrations.Any(r => r.Attribute.Projection))
        {
            graphqlBuilder.AddProjections();
            // Declares the entity key as a projection requirement on hand-written
            // [ExtendObjectType] resolvers, which would otherwise receive a parent
            // whose key was never selected. See QueryModelProjection.
            graphqlBuilder.TryAddTypeInterceptor(
                new QueryModelProjectionRequirementInterceptor(config)
            );
        }
    }

    /// <summary>
    /// Registers the consumer's type modules, type extensions and schema callbacks, the callbacks last.
    /// </summary>
    private static void AddConsumerSchemaExtensions(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config
    )
    {
        // Register additional TypeModules provided by consumers via AddTypeModule<T>().
        foreach (var typeModuleType in config.AdditionalTypeModules)
        {
            services.AddSingleton(typeModuleType);
            AddTypeModuleMethod.MakeGenericMethod(typeModuleType).Invoke(null, [graphqlBuilder]);
        }

        // Register additional type extensions provided by consumers
        // via AddTypeExtension<T>() or AddTypeExtensions(assembly).
        foreach (var typeExtensionType in config.AdditionalTypeExtensions)
        {
            AddTypeExtensionMethod
                .MakeGenericMethod(typeExtensionType)
                .Invoke(null, [graphqlBuilder]);
        }

        // Apply consumer-provided schema configuration callbacks last,
        // so they can override any standard Trax configuration.
        foreach (var schemaConfiguration in config.SchemaConfigurations)
        {
            schemaConfiguration(graphqlBuilder);
        }
    }

    /// <summary>
    /// Registers the exposure and collision interceptors, the policy validators and the event
    /// handlers that feed the subscriptions.
    /// </summary>
    private static void AddSchemaCensusAndEventHandlers(
        IServiceCollection services,
        IRequestExecutorBuilder graphqlBuilder,
        GraphQLConfiguration config,
        SchemaNameCensus nameCensus
    )
    {
        // Turns [TraxAuthorize] on any resolver into @authorize, and censuses the fields type
        // extensions add. Registered on every host: a query model's or an output type's own member
        // can carry [TraxAuthorize] on a host with no type extension at all, and its gate must not
        // depend on whether one happens to be registered. Registered after the ConfigureSchema
        // callbacks, as before, so the census reads the schema they contributed to.
        var exposureReport = new TypeExtensionExposureReport();
        services.AddSingleton(exposureReport);
        graphqlBuilder.TryAddTypeInterceptor(
            new TypeExtensionExposureInterceptor(config, exposureReport)
        );

        // A type extension's field that lands on a name Trax or another extension already uses.
        graphqlBuilder.TryAddTypeInterceptor(
            new SchemaFieldCollisionInterceptor(nameCensus, exposureReport)
        );
        services.AddHostedService<TypeExtensionExposureValidator>();

        // Every policy an @authorize directive in the built schema names is registered, whoever
        // put the directive there.
        services.AddHostedService<SchemaAuthorizationPolicyValidator>();
        // And every policy a train's [TraxAuthorize] names, which no directive carries.
        services.AddHostedService<TrainAuthorizationPolicyValidator>();

        // Every field that takes a where or order argument authorizes the gated types those
        // inputs reach, whoever contributed the field: a query model's entry field, a type
        // extension's resolver, a filtered navigation. A field with no such argument is untouched.
        graphqlBuilder.TryAddTypeInterceptor(new NavigationInputAuthorizationInterceptor());

        // Registered unconditionally, so remote lifecycle events and data-change signals reach
        // HotChocolate subscriptions whether UseBroadcaster() was called before AddTraxGraphQL or
        // after it. This used to be gated on ITrainEventReceiver already being in the collection,
        // which made the answer depend on where the caller happened to be in their own startup:
        // calling UseBroadcaster() afterwards dropped both handlers silently.
        //
        // Registering them with no broadcaster present costs nothing and cannot fail. The only
        // thing that resolves ITrainEventHandler is TrainEventReceiverService, which exists only
        // when a receiver does, so without one these are never constructed. Their sole required
        // dependency, ITopicEventSender, comes from the AddInMemorySubscriptions() call above and
        // is therefore always present when this line runs.
        services.AddTransient<ITrainEventHandler, GraphQLTrainEventHandler>();
        services.AddTransient<ITrainEventHandler, GraphQLDataChangeHandler>();

        // Junction events reach this handler two ways: on the run's path for a run on this host,
        // and through TrainEventReceiverService for a run on another. Neither happens unless the
        // host called AddJunctionEvents(), so without it this is never resolved. A singleton,
        // because the run's path resolves it once per step and it holds no per-request state.
        services.AddSingleton<IJunctionEventHandler, GraphQLJunctionEventHandler>();
    }

    /// <summary>
    /// Binds every query model to its filter input, so a navigation from another model's filter
    /// reaches the same input the model's own entry field uses: the host's override when it
    /// supplied one, otherwise the input built from the model's exposed field set.
    /// </summary>
    private static void BindQueryModelFilterTypes(
        HotChocolate.Data.Filters.IFilterConventionDescriptor convention,
        GraphQLConfiguration config
    )
    {
        foreach (var reg in config.ModelRegistrations.DistinctBy(r => r.EntityType))
            convention.BindRuntimeType(
                reg.EntityType,
                reg.FilterInputType
                    ?? typeof(QueryModelFilterInputType<>).MakeGenericType(reg.EntityType)
            );
    }

    /// <summary>The sort counterpart of <see cref="BindQueryModelFilterTypes"/>.</summary>
    private static void BindQueryModelSortTypes(
        HotChocolate.Data.Sorting.ISortConventionDescriptor convention,
        GraphQLConfiguration config
    )
    {
        foreach (var reg in config.ModelRegistrations.DistinctBy(r => r.EntityType))
            convention.BindRuntimeType(
                reg.EntityType,
                reg.SortInputType
                    ?? typeof(QueryModelSortInputType<>).MakeGenericType(reg.EntityType)
            );
    }

    /// <summary>
    /// Registers the Trax GraphQL schema on a named HotChocolate server ("trax").
    /// This avoids conflicts with a consumer's own default GraphQL schema.
    /// Only trains annotated with <c>[TraxQuery]</c> or <c>[TraxMutation]</c> get typed operations generated.
    /// </summary>
    /// <remarks>
    /// Requires <c>services.AddTrax(trax => ...)</c> to have been called first; otherwise this
    /// throws <see cref="InvalidOperationException"/>. The trains it exposes are the ones
    /// registered by <c>AddMediator(...)</c> inside <c>AddTrax</c>. Pair it with
    /// <see cref="UseTraxGraphQL(WebApplication, string, Action{IEndpointConventionBuilder}?)"/> on the
    /// built app, which maps the endpoint (at <c>/trax/graphql</c> by default). It also calls
    /// <see cref="Trax.Api.Extensions.ApiServiceExtensions.AddTraxApi"/>, so do not call that separately.
    /// </remarks>
    public static IServiceCollection AddTraxGraphQL(this IServiceCollection services) =>
        services.AddTraxGraphQL(builder => builder);

    /// <summary>
    /// Maps the Trax GraphQL endpoint at the specified route prefix.
    /// Uses a named schema so it coexists with other HotChocolate schemas
    /// in the same application. Use the optional <paramref name="configure"/> callback
    /// to apply endpoint conventions such as rate limiting.
    /// </summary>
    /// <remarks>
    /// The schema download (<c>?sdl</c>, <c>/schema</c>, <c>/schema.graphql</c>) and the GraphQL IDE
    /// on this endpoint follow the same per-request decision as introspection: allowed in
    /// Development, refused with 404 elsewhere, unless <c>AllowIntrospection(predicate)</c> says
    /// otherwise.
    /// Every contract schema the builder added is mapped at its own path with the same gates. On a
    /// host that serves only contract schemas, nothing is mapped at <paramref name="routePrefix"/>.
    /// A WebSocket upgrade to this endpoint that carries an <c>Origin</c> header is accepted only
    /// when the origin is on the endpoint's own host or is allowed, and is refused with
    /// <c>403</c> otherwise. The allowed origins are set with
    /// <c>TraxGraphQLBuilder.AllowSocketOrigins(...)</c>, and default to the host's CORS default
    /// policy. An upgrade with no <c>Origin</c> header is accepted.
    /// <para>
    /// Gate the whole endpoint with <c>TraxGraphQLBuilder.RequireAuthorization(policy)</c> on
    /// <c>AddTraxGraphQL</c>, not with a <c>RequireAuthorization</c> convention here: a convention
    /// is enforced, but the startup exposure checks count only the builder's gate.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// builder.Services.AddTraxGraphQL(graphql => graphql.RequireAuthorization("AdminPolicy"));
    ///
    /// app.UseTraxGraphQL(configure: endpoint => endpoint
    ///     .RequireRateLimiting("graphql"));
    /// </code>
    /// </example>
    public static WebApplication UseTraxGraphQL(
        this WebApplication app,
        string routePrefix = "/trax/graphql",
        Action<IEndpointConventionBuilder>? configure = null
    )
    {
        if (app.Services.GetService<GraphQLConfiguration>() is not { } graphQLConfiguration)
            throw new InvalidOperationException(
                "UseTraxGraphQL() requires AddTraxGraphQL() to be called first. "
                    + "Call builder.Services.AddTraxGraphQL(...) after AddTrax(...) and before "
                    + "builder.Build()."
            );

        RefuseSharedContractPaths(graphQLConfiguration, routePrefix);

        // The WebSocket upgrade middleware is wired at the front of the pipeline
        // by WebSocketsStartupFilter (registered in AddTraxGraphQL), so it always
        // runs before endpoint execution regardless of host middleware ordering.
        // The schema download gate and the socket-origin check are the ones every Trax-built
        // schema is mapped with.
        // A host that serves only contract schemas has no trax schema to map.
        if (graphQLConfiguration.TraxSchemaServed)
        {
            var endpoint = TraxSchemaHardening.Map(
                app,
                routePrefix,
                SchemaName,
                graphQLConfiguration
            );
            configure?.Invoke(endpoint);
            graphQLConfiguration.MappedRoutePrefix = routePrefix;
        }

        // Every schema Trax builds beside it, at its own path, with the same gates.
        foreach (var built in graphQLConfiguration.BuiltSchemas)
        {
            var builtEndpoint = TraxSchemaHardening.Map(
                app,
                built.Path,
                built.Name,
                graphQLConfiguration.BuiltSchemaProtections[built.Name]
            );
            configure?.Invoke(builtEndpoint);
            graphQLConfiguration.MappedContractPaths[built.Name] = built.Path;
        }

        return app;
    }

    /// <summary>
    /// Refuses a contract schema whose path is the trax schema's <paramref name="routePrefix"/> or
    /// the operations console's, which routing would otherwise find ambiguous on the first request.
    /// </summary>
    private static void RefuseSharedContractPaths(
        GraphQLConfiguration configuration,
        string routePrefix
    )
    {
        foreach (var built in configuration.BuiltSchemas)
        {
            if (configuration.TraxSchemaServed && SamePath(built.Path, routePrefix))
                throw new InvalidOperationException(
                    $"The contract schema '{built.Name}' is at '{built.Path}', where UseTraxGraphQL "
                        + "maps the trax schema. Give the contract a path of its own with At(...), or "
                        + "pass UseTraxGraphQL another routePrefix."
                );
            if (configuration.MappedConsolePath is { } console && SamePath(built.Path, console))
                throw new InvalidOperationException(
                    $"The contract schema '{built.Name}' is at '{built.Path}', where "
                        + "UseTraxApiDashboard maps the operations console. Give the contract a "
                        + "path of its own with At(...)."
                );
        }
    }

    /// <summary>Whether two route paths name one route: trimmed, without a trailing slash, any case.</summary>
    internal static bool SamePath(string first, string second) =>
        string.Equals(
            "/" + first.Trim().Trim('/'),
            "/" + second.Trim().Trim('/'),
            StringComparison.OrdinalIgnoreCase
        );

    /// <summary>The trains registered in <paramref name="services"/> so far.</summary>
    internal static IReadOnlyList<TrainRegistration> DiscoverTrains(IServiceCollection services) =>
        ResolveTrainDiscoveryService(services).DiscoverTrains();

    /// <summary>
    /// Returns a <see cref="ITrainDiscoveryService"/> that reflects the current
    /// <see cref="IServiceCollection"/> contents. Prefers an instance/factory
    /// registered by the consumer (used by tests that substitute a mock), and
    /// falls back to scanning the live collection when none is registered.
    /// </summary>
    private static ITrainDiscoveryService ResolveTrainDiscoveryService(IServiceCollection services)
    {
        var descriptor = services.LastOrDefault(sd =>
            sd.ServiceType == typeof(ITrainDiscoveryService)
        );
        if (descriptor?.ImplementationInstance is ITrainDiscoveryService instance)
            return instance;

        return new TrainDiscoveryService(services);
    }

    /// <summary>
    /// Enforces the GraphQL exposure authorization rule for every train exposed via
    /// <c>[TraxQuery]</c>/<c>[TraxMutation]</c>: it must declare <c>[TraxAuthorize]</c> or
    /// <c>[TraxAllowAnonymous]</c> (never both), and <c>[TraxAllowAnonymous]</c> is contradictory
    /// when the endpoint is gated via <c>RequireAuthorization()</c>. Shares the decision with the
    /// query-model side via <see cref="ExposureAuthorizationRule"/>. Collects every offending train
    /// so a single host-startup failure lists them all rather than surfacing one at a time.
    /// </summary>
    private static void ValidateTrainExposureAuthorization(
        IReadOnlyList<TrainRegistration> registrations,
        bool endpointGated
    )
    {
        var violations = new List<string>();

        // A [TraxBroadcast] train streams its runs to subscribers, which exposes them as surely
        // as a query field does, so it answers the same question.
        foreach (
            var reg in registrations.Where(r => r.IsQuery || r.IsMutation || r.IsBroadcastEnabled)
        )
        {
            var violation = ExposureAuthorizationRule.Evaluate(
                hasAuthorize: reg.HasAuthorizeAttribute,
                hasAllowAnonymous: reg.HasAllowAnonymousAttribute,
                endpointGated: endpointGated
            );

            if (violation != ExposureViolation.None)
                violations.Add(
                    ExposureAuthorizationRule.BuildMessage(
                        reg.IsQuery || reg.IsMutation
                            ? "GraphQL-exposed train"
                            : "[TraxBroadcast] train",
                        reg.ServiceType.FullName.NotNull(),
                        violation
                    )
                );
        }

        if (violations.Count == 0)
            return;

        throw new InvalidOperationException(
            "Trax GraphQL exposure authorization check failed:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations.Select(v => "  - " + v))
        );
    }
}
