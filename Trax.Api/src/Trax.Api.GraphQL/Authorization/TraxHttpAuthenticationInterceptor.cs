using HotChocolate;
using HotChocolate.AspNetCore;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.Auth;
using Trax.Api.GraphQL.Configuration;

namespace Trax.Api.GraphQL.Authorization;

/// <summary>
/// The one HotChocolate HTTP request interceptor Trax installs: it establishes
/// <see cref="HttpContext.User"/> for a GraphQL HTTP request. It never refuses one; the endpoint
/// policy is evaluated in the request pipeline.
/// </summary>
/// <remarks>
/// <para>
/// HotChocolate keeps a single <see cref="IHttpRequestInterceptor"/> per schema, so authentication
/// and the endpoint check live in one class rather than two that would replace each other.
/// </para>
/// <para>
/// <b>With an endpoint policy</b> (<c>RequireAuthorization(...)</c> on the GraphQL builder), the
/// request is authenticated with that policy's own schemes, which is what ASP.NET Core does for an
/// endpoint gated by the same policy. The policy is evaluated by the request pipeline, for every
/// operation on every transport, inside execution: a refused request therefore reaches the
/// diagnostic listeners, so the audit trail records it.
/// </para>
/// <para>
/// <b>Without one</b>, a request that nothing upstream authenticated is authenticated against
/// the schemes the Trax auth packages registered (the ones <c>TraxAuthPolicy</c> names), in
/// registration order, first success wins, so <c>@authorize</c> sees the caller on a host with
/// several schemes and no default. A scheme the host registered for another route is not tried,
/// so it cannot authenticate a GraphQL caller. A request that matches no scheme stays anonymous
/// and <c>@authorize</c> refuses whatever it gates.
/// </para>
/// <para>
/// HotChocolate calls this only for GraphQL execution requests, so the Nitro IDE page and
/// WebSocket upgrades are unaffected. See
/// <c>docs/adr/0010-a-scheme-policy-requires-its-scheme.md</c>.
/// </para>
/// </remarks>
internal sealed class TraxHttpAuthenticationInterceptor(Hardening.ISchemaProtections configuration)
    : DefaultHttpRequestInterceptor
{
    public override async ValueTask OnCreateAsync(
        HttpContext context,
        IRequestExecutor requestExecutor,
        OperationRequestBuilder requestBuilder,
        CancellationToken cancellationToken
    )
    {
        var services = context.RequestServices;

        if (configuration.AuthorizationRequired)
        {
            var policy =
                await services
                    .GetRequiredService<IAuthorizationPolicyProvider>()
                    .GetPolicyAsync(EndpointPolicy.Name(configuration))
                    .ConfigureAwait(false)
                ?? throw new InvalidOperationException(
                    $"The GraphQL endpoint policy '{EndpointPolicy.Name(configuration)}' is not registered."
                );

            if (policy.AuthenticationSchemes.Count > 0)
                await services
                    .GetRequiredService<IPolicyEvaluator>()
                    .AuthenticateAsync(policy, context)
                    .ConfigureAwait(false);
            else
                await AuthenticateWithAnySchemeAsync(context).ConfigureAwait(false);

            // The policy itself is evaluated in the request pipeline, which refuses the request
            // from inside execution so the refusal is instrumented like any other request.
        }
        else
        {
            await AuthenticateWithAnySchemeAsync(context).ConfigureAwait(false);
        }

        await base.OnCreateAsync(context, requestExecutor, requestBuilder, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Leaves an already authenticated user alone; otherwise tries each scheme a Trax auth package
    /// registered and keeps the first principal that authenticates.
    /// </summary>
    private static async Task AuthenticateWithAnySchemeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true)
            return;

        var policies = context.RequestServices.GetService<IAuthorizationPolicyProvider>();
        if (policies is null)
            return;

        // TraxAuthPolicy names exactly the schemes AddTrax*Auth registered, in registration order.
        // Without it no Trax scheme exists, and nothing is tried.
        var traxPolicy = await policies
            .GetPolicyAsync(TraxAuthClaimTypes.TraxAuthPolicy)
            .ConfigureAwait(false);
        if (traxPolicy is null)
            return;

        foreach (var scheme in traxPolicy.AuthenticationSchemes)
        {
            var result = await context.AuthenticateAsync(scheme).ConfigureAwait(false);
            if (result.Succeeded && result.Principal is not null)
            {
                context.User = result.Principal;
                return;
            }
        }
    }
}
