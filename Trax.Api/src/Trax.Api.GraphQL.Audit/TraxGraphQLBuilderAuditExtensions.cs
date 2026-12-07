using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Api.Services.BulkOperations;

namespace Trax.Api.GraphQL.Audit;

/// <summary>
/// Fluent extension on <see cref="TraxGraphQLBuilder"/> that registers the
/// audit channel, listener, background writer, options, and sink.
/// </summary>
/// <remarks>
/// NO WARRANTY. Trax auth is plumbing, not a security product. You are solely
/// responsible for securing systems that use it. See SECURITY-DISCLAIMER.md.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-audit/add-audit">SDK reference</seealso>
public static class TraxGraphQLBuilderAuditExtensions
{
    /// <summary>
    /// Wires the Trax GraphQL audit pipeline: registers the singleton channel,
    /// the hosted background writer, the sink <typeparamref name="TSink"/>, and
    /// the diagnostic listener that captures each request, on every schema Trax builds: the trax
    /// schema and each contract schema (<c>AddContractSchema</c>). An entry for a schema other than
    /// the trax schema names it under <see cref="TraxAuditEntry.SchemaKey"/> in its metadata.
    /// </summary>
    /// <typeparam name="TSink">Consumer-provided sink implementation.</typeparam>
    /// <param name="builder">The Trax GraphQL builder.</param>
    /// <param name="configure">Optional hook for tweaking <see cref="TraxAuditOptions"/>.</param>
    /// <remarks>
    /// NO WARRANTY. Trax auth is plumbing, not a security product. You are solely
    /// responsible for securing systems that use it. See SECURITY-DISCLAIMER.md.
    /// </remarks>
    public static TraxGraphQLBuilder AddAudit<TSink>(
        this TraxGraphQLBuilder builder,
        Action<TraxAuditOptions>? configure = null
    )
        where TSink : class, ITraxAuditSink
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;

        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<TraxAuditChannel>();
        services.AddScoped<ITraxAuditSink, TSink>();
        services.TryAddSingleton<ITraxAuditRedactor, DefaultAuditRedactor>();
        services.AddSingleton<TraxGraphQLAuditListener>();
        // A socket refused at connection_init never reaches the listener.
        services.AddSingleton<ISocketRefusalObserver, TraxSocketRefusalAudit>();
        // A bulk operation's batches run after the request that started it has been audited.
        services.AddSingleton<IBulkOperationObserver, TraxBulkOperationAudit>();
        services.AddSingleton<IHostedService, TraxAuditWriter>();

        // The options pattern's startup validation: an out-of-range value refuses the host
        // before any hosted service starts (docs/adr/0001-a-misconfigured-host-fails-at-startup.md).
        services.AddOptions<TraxAuditOptions>().ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<TraxAuditOptions>,
                TraxAuditOptionsValidator
            >()
        );
        if (configure is not null)
            services.Configure(configure);

        EnsureDisclaimerLog(services);

        // Every schema Trax builds, the trax schema and each contract schema beside it, is audited alike.
        builder.ConfigureEverySchema(schema =>
        {
            // HotChocolate 16 activates diagnostic listeners out of the schema container,
            // which no longer forwards to the application container. Bridge the services
            // the listener is constructed from.
            schema.BridgeApplicationService<IHttpContextAccessor>();
            schema.BridgeApplicationService<TraxAuditChannel>();
            schema.BridgeApplicationService<IOptions<TraxAuditOptions>>();
            schema.BridgeApplicationService<ITraxAuditRedactor>();
            schema.BridgeApplicationService<TimeProvider>();
            schema.BridgeApplicationService<ILogger<TraxGraphQLAuditListener>>();
            schema.AddDiagnosticEventListener<TraxGraphQLAuditListener>();
        });

        return builder;
    }

    private static void EnsureDisclaimerLog(IServiceCollection services)
    {
        if (services.Any(sd => sd.ImplementationType == typeof(TraxAuditDisclaimerHostedService)))
            return;

        services.AddSingleton<IHostedService, TraxAuditDisclaimerHostedService>();
    }
}
