using System.ComponentModel;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Execution.Caching;
using HotChocolate.Execution.Configuration;
using HotChocolate.Features;
using HotChocolate.Language;
using HotChocolate.PersistedOperations;
using HotChocolate.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Trax.Api.GraphQL.Configuration;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.PersistedOperations.Broadcasting;
using Trax.Api.GraphQL.PersistedOperations.Configuration;
using Trax.Api.GraphQL.PersistedOperations.Middleware;
using Trax.Api.GraphQL.PersistedOperations.Storage;
using Trax.Api.GraphQL.PersistedOperations.Storage.Validation;
using Trax.Api.GraphQL.Validation;
using Trax.Effect.Configuration.Deploy;

namespace Trax.Api.GraphQL.PersistedOperations.Extensions;

/// <summary>
/// Public entry point. Adds persisted GraphQL operations to a Trax GraphQL
/// pipeline.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/persisted-operations/use-persisted-operations">SDK reference</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/persisted-operations/use-persisted-operations-enforcement">SDK reference</seealso>
public static class TraxGraphQLBuilderPersistedOperationsExtensions
{
    /// <summary>
    /// Wires persisted-operations enforcement, storage, optional cache, and
    /// optional cross-node invalidation. Call once during service registration.
    /// </summary>
    /// <example>
    /// <code>
    /// builder.Services.AddTraxGraphQL(graphql => graphql
    ///     .AddDbContext&lt;ClientDataContext&gt;()
    ///     .UsePersistedOperations(opts => opts
    ///         .RequirePersisted(true)
    ///         .LogNonPersistedRequests(true)
    ///         .SingleNode()
    ///     )
    /// );
    /// </code>
    /// </example>
    /// <remarks>
    /// Storage uses the existing Trax <c>IDataContextProviderFactory</c>
    /// registered by <c>AddEffects(...).UsePostgres(...)</c>. The persisted-
    /// operation tables (<c>trax.persisted_operation</c>,
    /// <c>trax.persisted_operation_history</c>) live in the same <c>trax</c>
    /// schema as the rest of the Trax tables.
    /// <para>
    /// It adds nothing to the <c>operations</c> namespace. The management fields
    /// (<c>persistedOperations { ... }</c> at the root) are served only once the host declares who
    /// may use them with <c>GateManagement(...)</c>; without it the endpoint enforces persisted
    /// operations, the dashboard shows no management pages, and documents are managed out of band
    /// (a deploy step or a migration calling the service).
    /// </para>
    /// </remarks>
    public static TraxGraphQLBuilder UsePersistedOperations(
        this TraxGraphQLBuilder builder,
        Action<PersistedOperationsBuilder> configure
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var poBuilder = new PersistedOperationsBuilder();
        configure(poBuilder);
        var options = poBuilder.Build();

        var services = builder.Services;

        // One set of options per process, and this one wins over AddPersistedOperationStore's in
        // either order: the store registers its own only when none is there yet, and this
        // replaces one it finds. A store that declared a different gate is refused at startup.
        services.RemoveAll<PersistedOperationsOptions>();
        services.AddSingleton(options);
        services.AddHostedService<PersistedOperations.Startup.PersistedOperationStoreGateValidator>();
        services.AddHostedService<PersistedOperations.Startup.PersistedOperationsAllowlistEnvironmentValidator>();

        // Which boundary is in front of this endpoint is invisible in a running system: the schema
        // is the same either way. Say it once at startup so it can be checked where it is claimed.
        services.AddHostedService<PersistedOperations.Startup.PersistedOperationsEnforcementReporter>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<PersistedOperationCacheGeneration>();

        AddCacheAndBroadcaster(services, options);
        AddValidatorAndManagementGate(services);
        AddManagementFields(builder, options);
        AddStorage(services);

        // HotChocolate's persisted-operation middleware resolves
        // IOperationDocumentStorage from the schema-scoped service provider.
        // Register it on the schema services so the request executor finds it. Every schema Trax
        // builds gets it, a contract schema's documents under its own id prefix.
        builder.ConfigureEverySchema(schema =>
        {
            // HC's schema-services container does not forward to root. HotChocolate 16
            // replaced IApplicationServiceProvider with an explicit bridge:
            // AddApplicationService makes a root-container registration resolvable from
            // the schema-scoped provider the persisted-operation middleware uses.
            schema.AddApplicationService<DbPersistedOperationStorage>();
            schema.AddApplicationService<HotChocolateOperationCacheInvalidator>();

            AddTraxCaches(schema, options);
            AddDocumentStorage(schema);
            UseRequestMiddleware(schema);
        });

        return builder;
    }

    private static void AddCacheAndBroadcaster(
        IServiceCollection services,
        PersistedOperationsOptions options
    )
    {
        // Cache: in-memory wrapper if enabled, else no-op.
        if (options.CacheEnabled)
        {
            services.AddMemoryCache();
            services.AddSingleton<IPersistedOperationCache, InMemoryPersistedOperationCache>();
        }
        else
        {
            services.AddSingleton<IPersistedOperationCache, NoOpPersistedOperationCache>();
        }

        // Broadcaster: RabbitMQ if configured, else no-op.
        if (!string.IsNullOrEmpty(options.RabbitMqConnectionString))
        {
            // The deploy export reports the broker, so the host is deployed beside one.
            DeployFact.Add(services, DeployFact.Transport, "rabbitmq");
            services.AddSingleton<
                IPersistedOperationBroadcaster,
                RabbitMqPersistedOperationBroadcaster
            >();
            services.AddSingleton<PersistedOperationReceiverService>();
            services.AddHostedService(sp =>
                sp.GetRequiredService<PersistedOperationReceiverService>()
            );
        }
        else
        {
            services.AddSingleton<
                IPersistedOperationBroadcaster,
                NoOpPersistedOperationBroadcaster
            >();
        }
    }

    private static void AddValidatorAndManagementGate(IServiceCollection services)
    {
        // Validator: HotChocolate-backed in this path (we have a schema in process).
        // Replace overrides the no-op default from AddPersistedOperationStore if it
        // was also called.
        services.Replace(
            ServiceDescriptor.Singleton<IPersistedOperationValidator>(
                sp => new HotChocolateSchemaValidator(sp)
            )
        );

        // Capability marker: presence in DI signals to consumers (dashboard)
        // that the full persisted-operations subsystem is wired in.
        services.AddSingleton<IPersistedOperationsCapability, PersistedOperationsCapability>();

        // The same gate, for a surface that calls the service on a person's behalf without
        // GraphQL (the Blazor dashboard), so it refuses whom the fields refuse. Scoped, so its
        // policies are evaluated with the caller's services, as the fields' are.
        services.Replace(
            ServiceDescriptor.Scoped<
                Services.IPersistedOperationsManagementGate,
                Services.PersistedOperationsManagementGate
            >()
        );
        // What operations.config.canManagePersistedOperations asks, so the console learns whether
        // to show its management pages from a field every host serves. The gate answers false
        // until the fields below are served.
        services.Replace(
            ServiceDescriptor.Scoped<
                Trax.Api.GraphQL.Queries.IPersistedOperationsManagementAccess,
                Services.PersistedOperationsManagementAccess
            >()
        );
    }

    private static void AddManagementFields(
        TraxGraphQLBuilder builder,
        PersistedOperationsOptions options
    )
    {
        // The management fields live at the root, behind the gate the host declared for them, and
        // never under operations: turning on persisted operations exposes nothing of the admin
        // namespace, and a pipeline that uploads documents needs none of its credential. With no
        // gate declared the fields are not served.
        if (options.ManagementServed)
        {
            builder.FeatureRootFields.Add("persistedOperations");
            builder.ConfigureSchema(schema =>
            {
                schema.AddType(new ObjectType<GraphQL.PersistedOperationQueries>());
                schema.AddType(new ObjectType<GraphQL.PersistedOperationMutations>());
                schema.AddTypeExtension(
                    ManagementRoot<GraphQL.PersistedOperationQueries>(
                        "RootQuery",
                        "Persisted-operation management: the stored documents and their history. "
                            + "Behind the management gate the host declared.",
                        options
                    )
                );
                schema.AddTypeExtension(
                    ManagementRoot<GraphQL.PersistedOperationMutations>(
                        "RootMutation",
                        "Persisted-operation management: upload, deactivate and restore stored "
                            + "documents. Behind the management gate the host declared.",
                        options
                    )
                );
            });
        }
    }

    private static void AddStorage(IServiceCollection services)
    {
        // HotChocolate cache invalidator. The schema name is captured below
        // inside ConfigureSchema so the invalidator can evict the right executor.
        services.AddSingleton<HotChocolateOperationCacheInvalidator>();

        // Every exposed machine's documents, generated from the built schema and registered before the host
        // serves. See Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md.
        services.TryAddSingleton<Services.MachineDocumentRegistry>();
        services.TryAddSingleton<Trax.Api.GraphQL.TypeModules.IMachineIrOrder>(sp =>
            sp.GetRequiredService<Services.MachineDocumentRegistry>()
        );
        services.AddHostedService<PersistedOperations.Startup.MachineDocumentRegistration>();

        // Storage: implements both IPersistedOperationStore and the HC hot-path.
        services.AddSingleton<DbPersistedOperationStorage>();
        services.AddSingleton<IPersistedOperationStore>(sp =>
            sp.GetRequiredService<DbPersistedOperationStorage>()
        );
        services.TryAddSingleton<
            Services.IPersistedOperationsService,
            Services.PersistedOperationsService
        >();

        // Allowlist matcher and the decision the enforcement middleware asks.
        services.AddSingleton<AllowlistMatcher>();
        services.AddSingleton<PersistedOperationPolicy>();
    }

    private static void AddTraxCaches(
        IRequestExecutorBuilder schema,
        PersistedOperationsOptions options
    )
    {
        // Substitute caches that can be emptied and that stamp their entries. HotChocolate's
        // own document and prepared-operation caches assume a persisted-operation id maps to
        // one document forever: they expose no way to drop an entry and never expire, which
        // is exactly what re-uploading or deactivating a document under an existing id needs.
        // Both are sized from the host's schema options, as HotChocolate sizes its own.
        // See docs/adr/0034-a-cached-persisted-operation-is-never-older-than-the-last-change-or-its-maximum-age.md.
        //
        // HotChocolate keeps the document cache as an application service keyed by schema
        // name (TryAdd), and every AddGraphQL call for the schema forwards the schema's
        // IDocumentCache to it. Registering Trax's under the same key, with Add, makes it the
        // one every forward resolves, whatever order the host calls AddGraphQL in.
        var schemaName = schema.Name;
        schema.Services.AddKeyedSingleton<IDocumentCache>(
            schemaName,
            (applicationServices, _) =>
                new ClearableDocumentCache(
                    HostSchemaOptions(applicationServices, schemaName).OperationDocumentCacheSize,
                    applicationServices.GetRequiredService<PersistedOperationCacheGeneration>(),
                    applicationServices.GetRequiredService<TimeProvider>(),
                    options.CacheMaxAge
                )
        );
        schema.ConfigureSchemaServices(
            (applicationServices, sc) =>
            {
                sc.AddSingleton(_ =>
                    applicationServices.GetRequiredKeyedService<IDocumentCache>(schemaName)
                );
                sc.AddSingleton<IPreparedOperationCache>(
                    schemaServices => new ClearablePreparedOperationCache(
                        schemaServices
                            .GetRequiredService<ISchemaDefinition>()
                            .Features.GetRequired<IReadOnlySchemaOptions>()
                            .PreparedOperationCacheSize,
                        applicationServices.GetRequiredService<PersistedOperationCacheGeneration>(),
                        applicationServices.GetRequiredService<TimeProvider>(),
                        options.CacheMaxAge
                    )
                );
            }
        );
    }

    private static void AddDocumentStorage(IRequestExecutorBuilder schema)
    {
        schema.ConfigureSchemaServices(sc =>
            sc.AddSingleton<IOperationDocumentStorage>(sp =>
            {
                // Capture the schema name on the invalidator the first
                // time the schema services are built. ConfigureSchemaServices
                // runs lazily during executor build, by which time the root
                // provider has the singleton ready.
                sp.GetRequiredService<HotChocolateOperationCacheInvalidator>()
                    .SetSchemaName(schema.Name);
                RequireTraxCaches(sp);
                var storage = sp.GetRequiredService<DbPersistedOperationStorage>();
                // The trax schema's documents keep their ids; another schema's are stored under
                // "{schema}:", so one store serves every schema and no id names two documents.
                return string.Equals(
                    schema.Name,
                    Trax.Api.GraphQL.Hardening.TraxSchemaHardening.TraxSchemaName,
                    StringComparison.Ordinal
                )
                    ? storage
                    : new SchemaPrefixedDocumentStorage(storage, schema.Name);
            })
        );
        schema.UsePersistedOperationPipeline();
    }

    private static void UseRequestMiddleware(IRequestExecutorBuilder schema)
    {
        // Every cache the request fills is stamped with the generation it started in. This
        // wraps the document cache, the persisted-operation read and the operation cache.
        schema.UseRequest(
            PersistedOperationCacheScopeMiddleware.Create,
            key: PersistedOperationCacheScopeMiddleware.Key,
            before: WellKnownRequestMiddleware.DocumentCacheMiddleware
        );
        // A persisted-operation id runs only the document the store holds for it. This runs
        // before the document cache is consulted, so a document sent alongside an id is never
        // bound to it. See
        // docs/adr/0026-a-persisted-operation-id-means-one-document-on-every-node.md.
        schema.UseRequest(
            PersistedOperationIdBindingMiddleware.Create,
            key: PersistedOperationIdBindingMiddleware.Key,
            before: WellKnownRequestMiddleware.DocumentCacheMiddleware
        );
        // A machine document id this node does not serve is answered client-outdated or server-outdated
        // before anything is looked up or cached. See
        // Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md.
        schema.AddApplicationService<Services.MachineDocumentRegistry>();
        schema.UseRequest(
            MachineDocumentMiddleware.Create,
            key: MachineDocumentMiddleware.Key,
            before: WellKnownRequestMiddleware.DocumentCacheMiddleware
        );
        // HotChocolate keys caches Trax cannot empty on the operation id, which it derives from
        // the persisted-operation id; this adds the document's hash to it, so a re-upload under
        // the same id is a new key to them. It runs before validation because anything after
        // it (cost analysis, authorization) may normalize the document and fill one of them.
        schema.UseRequest(
            PersistedOperationIdHashMiddleware.Create,
            key: PersistedOperationIdHashMiddleware.Key,
            before: WellKnownRequestMiddleware.DocumentValidationMiddleware
        );
        // Enforcement runs here, after the document is parsed and before it is validated, so
        // every transport that reaches the executor gets the same decision. See
        // docs/adr/0013-persisted-operation-enforcement-runs-in-the-execution-pipeline.md.
        schema.UseRequest(
            PersistedOperationEnforcementMiddleware.Create,
            key: PersistedOperationEnforcementMiddleware.Key,
            after: WellKnownRequestMiddleware.DocumentParserMiddleware
        );
    }

    // persistedOperations on a root type: a namespace field carrying the management gate, so
    // everything under it is unreachable without it. A policy directive alone admits an
    // unauthenticated principal that satisfies the policy, so the field also requires an
    // authenticated caller, as the management gate the dashboard asks does.
    private static ObjectTypeExtension ManagementRoot<TNamespace>(
        string rootType,
        string description,
        PersistedOperationsOptions options
    )
        where TNamespace : class, new() =>
        new(d =>
        {
            d.Name(rootType);
            var field = NamespaceField
                .Mark(d.Field("persistedOperations"))
                .Description(description)
                .Type<ObjectType<TNamespace>>()
                .Resolve(_ => new TNamespace());
            AuthorizeDirectives.Apply(field, options.ManagementGate);
            // Apply adds the authenticated-caller directive for any gate; an empty gate still needs it.
            if (options.ManagementGate.Count == 0)
                field.Authorize(HotChocolate.Authorization.ApplyPolicy.BeforeResolver);
        });

    /// <summary>
    /// The schema options the host configured (<c>ModifyOptions</c>), read the way HotChocolate
    /// reads them to size its own document cache.
    /// </summary>
    private static SchemaOptions HostSchemaOptions(
        IServiceProvider applicationServices,
        string schemaName
    )
    {
        var setup = applicationServices
            .GetRequiredService<IOptionsMonitor<RequestExecutorSetup>>()
            .Get(schemaName);
        var schemaOptions = new SchemaOptions();
        foreach (var modify in setup.SchemaOptionModifiers)
            modify(schemaOptions);
        return schemaOptions;
    }

    /// <summary>
    /// Refuses to build the executor when something replaced Trax's caches: HotChocolate's own
    /// cannot be emptied and never expire, so a change to a persisted operation would not be seen.
    /// </summary>
    private static void RequireTraxCaches(IServiceProvider schemaServices)
    {
        if (
            schemaServices.GetRequiredService<IDocumentCache>() is not ClearableDocumentCache
            || schemaServices.GetRequiredService<IPreparedOperationCache>()
                is not ClearablePreparedOperationCache
        )
            throw new InvalidOperationException(
                "Persisted operations need Trax's document and prepared-operation caches, which "
                    + "a change to a persisted operation can empty, and something replaced them. "
                    + "Remove the registration of IDocumentCache or IPreparedOperationCache that "
                    + "follows UsePersistedOperations."
            );
    }

    /// <summary>
    /// Kept so existing hosts compile. Enforcement no longer needs it: <c>UsePersistedOperations</c>
    /// enforces inside HotChocolate's execution pipeline, which every transport passes through,
    /// so this adds nothing to the ASP.NET pipeline.
    /// </summary>
    /// <remarks>
    /// See <c>docs/adr/0013-persisted-operation-enforcement-runs-in-the-execution-pipeline.md</c>.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IApplicationBuilder UsePersistedOperationsEnforcement(
        this IApplicationBuilder app
    )
    {
        ArgumentNullException.ThrowIfNull(app);
        return app;
    }
}
