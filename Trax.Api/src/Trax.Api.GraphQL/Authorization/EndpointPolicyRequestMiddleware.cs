using System.Security.Claims;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.Auth;
using Trax.Api.GraphQL.Configuration;

namespace Trax.Api.GraphQL.Authorization;

/// <summary>
/// Evaluates the endpoint policy set with <c>RequireAuthorization(...)</c> on the GraphQL builder
/// for every operation the Trax schema executes, before the document is even looked up.
/// </summary>
/// <remarks>
/// The check sits in HotChocolate's request pipeline, which every transport goes through: an HTTP
/// request and every operation a socket carries reach it the same way, with the principal the
/// transport established. That is what makes the policy apply identically to both. A principal
/// that is not authenticated never satisfies it.
/// See <c>docs/adr/0009-the-endpoint-policy-applies-to-every-transport.md</c>.
/// </remarks>
internal static class EndpointPolicyRequestMiddleware
{
    /// <summary>The pipeline key, for ordering relative to HotChocolate's own middleware.</summary>
    public const string Key = "Trax.EndpointPolicy";

    /// <summary>Where the principal lives in a request's context data.</summary>
    private const string PrincipalKey = "ClaimsPrincipal";

    public static RequestDelegate Create(RequestDelegate next) => Create(next, protections: null);

    /// <summary>
    /// The middleware for one schema, under that schema's endpoint policy. With no
    /// <paramref name="protections"/> it reads the trax schema's from the request's services.
    /// </summary>
    public static RequestDelegate Create(
        RequestDelegate next,
        Hardening.ISchemaProtections? protections
    ) =>
        async context =>
        {
            if (!await IsAuthorizedAsync(context, protections).ConfigureAwait(false))
                throw new GraphQLException(
                    protections is Hardening.SchemaProtections { UnauthenticatedCode: { } code }
                    && Principal(context)?.Identity?.IsAuthenticated != true
                        ? ErrorBuilder.New().SetMessage("Not signed in.").SetCode(code).Build()
                        : NotAuthorized()
                );

            await next(context).ConfigureAwait(false);
        };

    /// <summary>The error every transport reports when the endpoint policy is not satisfied.</summary>
    public static IError NotAuthorized() =>
        ErrorBuilder.New().SetMessage("Not authorized.").SetCode("TRAX_AUTHORIZATION").Build();

    private static ClaimsPrincipal? Principal(RequestContext context) =>
        context.ContextData.TryGetValue(PrincipalKey, out var value)
        && value is ClaimsPrincipal principal
            ? principal
            : null;

    private static async ValueTask<bool> IsAuthorizedAsync(
        RequestContext context,
        Hardening.ISchemaProtections? protections
    )
    {
        var services = context.RequestServices;
        var configuration = protections ?? services.GetService<GraphQLConfiguration>();
        if (configuration?.AuthorizationRequired != true)
            return true;

        var user = Principal(context);

        return await EndpointPolicy
            .IsSatisfiedAsync(
                services.GetRequiredService<IAuthorizationService>(),
                configuration,
                user
            )
            .ConfigureAwait(false);
    }
}
