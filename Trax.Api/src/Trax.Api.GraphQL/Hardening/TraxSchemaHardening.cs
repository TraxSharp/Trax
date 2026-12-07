using ChilliCream.Nitro.App;
using HotChocolate;
using HotChocolate.AspNetCore;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Trax.Api.GraphQL.Authorization;
using Trax.Api.GraphQL.Errors;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.Introspection;
using Trax.Api.GraphQL.Startup;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Api.GraphQL.Validation;

namespace Trax.Api.GraphQL.Hardening;

/// <summary>
/// The protections every schema Trax builds is served with, applied in one place: the depth and
/// cost limits, the per-request operation cap, the introspection gate, the error filter, the
/// endpoint policy and its startup check, the HTTP authentication interceptor, the GET rule, the
/// socket-origin check, the socket interceptor with its credential re-check and operation limit,
/// and the subscription-auth wiring check. The trax schema and every contract schema go through
/// it, so a schema whose document someone else wrote is held to the same rules as Trax's own.
/// </summary>
/// <remarks>
/// Persisted operations are the one protection a feature package adds: it registers its
/// per-schema part with <c>TraxGraphQLBuilder.ConfigureEverySchema</c>, which Trax runs for every
/// schema it builds.
/// </remarks>
internal static class TraxSchemaHardening
{
    /// <summary>The name of the schema Trax generates from its trains, machines and query models.</summary>
    public const string TraxSchemaName = "trax";

    /// <summary>Applies every protection to <paramref name="schema"/>, from <paramref name="protections"/>.</summary>
    public static void Apply(
        IServiceCollection services,
        IRequestExecutorBuilder schema,
        ISchemaProtections protections
    )
    {
        // HotChocolate's @authorize handler, against ASP.NET Core's IAuthorizationService. Both
        // service calls are additive and idempotent, so a host's own policies are kept.
        services.AddLogging();
        services.AddAuthorization();
        if (protections is not SchemaProtections { AuthorizeDirective: false })
            schema.AddAuthorization();

        // The schema container does not forward to the application one, so the filter's logger
        // comes from the root provider HotChocolate exposes for exactly this.
        schema.AddErrorFilter(sp => new TraxErrorFilter(
            sp.GetRootServiceProvider().GetService<ILogger<TraxErrorFilter>>()
        ));

        // G1 — Max execution depth.
        schema.AddMaxExecutionDepthRule(
            protections.MaxExecutionDepth,
            skipIntrospectionFields: true
        );

        // G2 — Cost analyzer: a modest default, then the host's tuning.
        schema.ModifyCostOptions(opts =>
        {
            opts.MaxFieldCost = 1000;
            opts.DefaultResolverCost = 10;
            protections.CostOverride?.Invoke(opts);
        });

        ApplyIntrospectionGate(services, schema, protections);
        ApplyTransportDefaults(services, schema, protections);

        // G7 — endpoint authorization, for every operation on every transport. See
        // docs/adr/0009-the-endpoint-policy-applies-to-every-transport.md.
        if (protections.AuthorizationRequired)
        {
            services.AddSingleton<IHostedService>(sp => new TraxGraphQLAuthPolicyValidator(
                protections,
                sp.GetRequiredService<IAuthorizationPolicyProvider>()
            ));
            schema.UseRequest(
                next => EndpointPolicyRequestMiddleware.Create(next, protections),
                key: EndpointPolicyRequestMiddleware.Key,
                before: "DocumentCacheMiddleware"
            );
        }

        // G6 — Per-request operation cap, during validation, before any resolver runs.
        var maxOperations = protections.MaxOperationsPerRequest;
        schema.AddValidationRule((_, _) => new OperationCountValidatorRule(maxOperations));

        // One HTTP interceptor establishes the caller for both @authorize and the endpoint policy.
        // HotChocolate keeps a single IHttpRequestInterceptor per schema.
        schema.AddHttpRequestInterceptor(_ => new TraxHttpAuthenticationInterceptor(protections));
    }

    /// <summary>
    /// The introspection decision for <paramref name="schemaName"/>: the trax schema's is the
    /// application's <see cref="IntrospectionPolicy"/>; another schema's is keyed by its name.
    /// </summary>
    public static IntrospectionPolicy IntrospectionPolicyFor(
        IServiceProvider services,
        string schemaName
    ) =>
        string.Equals(schemaName, TraxSchemaName, StringComparison.Ordinal)
            ? services.GetRequiredService<IntrospectionPolicy>()
            : services.GetRequiredKeyedService<IntrospectionPolicy>(schemaName);

    /// <summary>
    /// Maps <paramref name="schemaName"/> at <paramref name="routePrefix"/> with its schema
    /// download gate and its socket-origin check, as <c>UseTraxGraphQL</c> maps the trax schema.
    /// </summary>
    public static IEndpointConventionBuilder Map(
        WebApplication app,
        string routePrefix,
        string schemaName,
        ISchemaProtections protections
    )
    {
        var endpoint = app.MapGraphQL(routePrefix, schemaName);
        // The schema download and the IDE follow the same per-request decision as introspection.
        SchemaDocumentGate.Apply(
            endpoint,
            new PathString(routePrefix.TrimEnd('/')),
            IntrospectionPolicyFor(app.Services, schemaName)
        );

        // A browser socket is accepted only from origins the host serves. The check wraps the
        // endpoint's handler, so it runs before HotChocolate accepts the upgrade. See
        // docs/adr/0007-a-browser-socket-is-accepted-only-from-origins-the-host-serves.md.
        var allowedOrigins = protections.SocketAllowedOrigins;
        endpoint.Add(endpointBuilder =>
        {
            var handler =
                endpointBuilder.RequestDelegate
                ?? throw new InvalidOperationException(
                    $"The GraphQL endpoint for the '{schemaName}' schema has no request handler to guard."
                );
            endpointBuilder.RequestDelegate = context =>
            {
                if (
                    context.WebSockets.IsWebSocketRequest
                    && !SocketOriginPolicy.IsAllowed(context, allowedOrigins)
                )
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                }

                return handler(context);
            };
        });
        return endpoint;
    }

    /// <summary>G3: introspection, the schema download and the IDE, decided per request.</summary>
    private static void ApplyIntrospectionGate(
        IServiceCollection services,
        IRequestExecutorBuilder schema,
        ISchemaProtections protections
    )
    {
        // HotChocolate reads the DisableIntrospection option once, when the executor is built and
        // no request exists, so the schema-level switch is always on and a request is let through
        // only by the allowance middleware. See docs/adr/0012-introspection-is-decided-per-request.md.
        var schemaName = schema.Name;
        if (string.Equals(schemaName, TraxSchemaName, StringComparison.Ordinal))
            services.TryAddSingleton(sp => new IntrospectionPolicy(
                protections.IntrospectionPredicate,
                sp.GetService<IHostEnvironment>()
            ));
        else
            services.TryAddKeyedSingleton(
                schemaName,
                (sp, _) =>
                    new IntrospectionPolicy(
                        protections.IntrospectionPredicate,
                        sp.GetService<IHostEnvironment>()
                    )
            );
        schema.DisableIntrospection(disable: true);

        // With no predicate the answer outside Development is always no, so the schema download
        // and the IDE are switched off in the schema's own server options too. That covers a host
        // that maps the endpoint itself, whose per-request gate it would otherwise skip.
        services
            .AddOptions<GraphQLServerOptions>(schemaName)
            .Configure<IServiceProvider>(
                (options, sp) =>
                {
                    // The IDE is served from the assets bundled in the ChilliCream.Nitro.App
                    // package, so opening it makes no request beyond the host.
                    options.Tool.ServeMode = ServeMode.Embedded;

                    if (
                        protections.IntrospectionPredicate is null
                        && sp.GetService<IHostEnvironment>()?.IsDevelopment() != true
                    )
                    {
                        options.EnableSchemaRequests = false;
                        options.Tool.Enable = false;
                    }
                }
            );
        schema.UseRequest(
            (factory, next) =>
                IntrospectionAllowanceMiddleware.Create(
                    IntrospectionPolicyFor(factory.Services, schemaName),
                    next
                ),
            key: IntrospectionAllowanceMiddleware.Key,
            before: WellKnownRequestMiddleware.DocumentValidationMiddleware
        );
    }

    /// <summary>
    /// G8 and G4 to G5: HTTP GET, socket origins, subscription auth and the per-connection
    /// operation limit.
    /// </summary>
    private static void ApplyTransportDefaults(
        IServiceCollection services,
        IRequestExecutorBuilder schema,
        ISchemaProtections protections
    )
    {
        // G8 — HTTP GET, off unless the host opts in; an opted-in GET still needs the
        // GraphQL-preflight header and runs queries only. Set on the schema, so it holds however
        // the host maps the endpoint. See docs/adr/0024-graphql-get-is-off-unless-the-host-opts-in.md.
        schema.ModifyServerOptions(options =>
        {
            options.EnableGetRequests = protections.GetRequestsAllowed;
            options.EnforceGetRequestsPreflightHeader = true;
            options.AllowedGetOperations = AllowedGetOperations.Query;
        });

        // G4 — Socket origins. The listener is on this schema, so it sees every socket the schema
        // serves however the host mapped it, and no socket for another schema. See
        // docs/adr/0007-a-browser-socket-is-accepted-only-from-origins-the-host-serves.md.
        schema.AddDiagnosticEventListener(_ => new SocketOriginListener(protections));

        // G5 — Subscription auth. One composite serves every token scheme, read from the completed
        // container on the first connection. See
        // docs/adr/0006-one-socket-interceptor-composes-every-token-scheme.md.
        services.TryAddSingleton(sp => new TraxApplicationServices(sp));
        schema.BridgeApplicationService<TraxApplicationServices>();
        schema.AddSocketSessionInterceptor(sp => new TraxCompositeSocketInterceptor(
            sp.GetRequiredService<TraxApplicationServices>(),
            protections.MaxOperationsPerConnection,
            protections.MaxConnectionLifetime,
            protections.ConnectionCredentialRecheckInterval
        )
        {
            Protections = protections,
            SchemaName = schema.Name,
        });

        // A connection runs a bounded number of operations at once. See
        // docs/adr/0015-a-socket-runs-a-bounded-number-of-operations.md.
        schema.UseRequest(
            SocketOperationLimitRequestMiddleware.Create,
            key: SocketOperationLimitRequestMiddleware.Key,
            before: "DocumentCacheMiddleware"
        );

        // A backstop: it fails the host if a token scheme is registered and HotChocolate's
        // accept-everything default is what would answer connection_init on this schema.
        var schemaName = schema.Name;
        services.AddSingleton<IHostedService>(sp => new TraxSubscriptionAuthWiringValidator(
            sp.GetRequiredService<IServiceProviderIsService>(),
            sp.GetRequiredService<IRequestExecutorProvider>(),
            schemaName
        ));
    }
}
