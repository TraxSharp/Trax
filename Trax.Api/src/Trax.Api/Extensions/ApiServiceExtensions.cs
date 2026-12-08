using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Trax.Api.Services.Authorization;
using Trax.Api.Services.HealthCheck;
using Trax.Api.Services.Metrics;
using Trax.Api.Services.Principal;
using Trax.Mediator.Services.Principal;
using Trax.Mediator.Services.TrainAuthorization;
using Trax.StateMachine.Persistence;

namespace Trax.Api.Extensions;

/// <summary>
/// Registers the services behind the Trax GraphQL API. <c>AddTraxGraphQL</c> calls
/// <see cref="AddTraxApi"/> for you.
/// </summary>
public static class ApiServiceExtensions
{
    /// <summary>
    /// Registers Trax API core services including health checks and per-train authorization.
    /// Core train discovery and execution services are provided by Trax.Mediator's
    /// <c>AddMediator()</c>.
    /// </summary>
    /// <remarks>
    /// Call it after <c>services.AddTrax(trax => ...)</c> with <c>AddMediator(...)</c> inside: it
    /// replaces the mediator's principal provider with one that reads the current HTTP request, and
    /// called first, the mediator's registration would win. <c>AddTraxGraphQL()</c> calls this for
    /// you, and its endpoint is mapped by <c>UseTraxGraphQL()</c>; call it directly only on a host
    /// that uses these services without the GraphQL schema. There is no <c>Use*</c> counterpart.
    /// A host's own <see cref="ITrainAuthorizationService"/> or <see cref="ITraxHealthService"/>
    /// is kept whether it is registered before or after this call; the defaults are added only
    /// when none is registered.
    /// </remarks>
    public static IServiceCollection AddTraxApi(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        // TryAdd: a host's own health service or train authorization service, registered before
        // or after this call, is the one resolved.
        services.TryAddScoped<ITraxHealthService, TraxHealthService>();
        services.TryAddScoped<ITrainAuthorizationService, TrainAuthorizationService>();
        // A state-machine event's Requires and RequiresPolicy rules are checked against the request's user.
        services.TryAddScoped<ICallerAuthorization, HttpCallerAuthorization>();

        // Singleton so the CPU sampler's previous-sample delta survives across requests.
        services.TryAddSingleton<ProcessCpuSampler>();

        // Replace the mediator's null-default principal provider with one backed
        // by IHttpContextAccessor so per-principal concurrency caps work for
        // real HTTP requests. Use Replace (not Add) because the mediator already
        // registered the null provider and both would otherwise resolve.
        services.Replace(
            ServiceDescriptor.Singleton<ICurrentPrincipalProvider, HttpContextPrincipalProvider>()
        );

        return services;
    }
}
