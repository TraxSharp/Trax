using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Trax.Api.Auth.Jwt;

/// <summary>
/// Maps the Development sign-in endpoint that hands out tokens from the
/// <see cref="TraxDevTokenIssuer"/>.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-auth/add-trax-jwt-auth">SDK reference</seealso>
public static class TraxDevTokenEndpoints
{
    /// <summary>The path <see cref="MapTraxDevTokens"/> maps when given none.</summary>
    public const string DefaultPattern = "/dev/token";

    /// <summary>
    /// In Development, maps <c>POST {pattern}</c>: <c>{ "name": "ada", "roles": ["staff"] }</c> to
    /// <c>{ "token": "…" }</c>, anonymous. A name or role the issuer refuses is a 400. In any other
    /// environment, or with no environment registered, it maps nothing and returns
    /// <see langword="null"/>, so a host calls it unconditionally.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The environment is Development and no <see cref="TraxDevTokenIssuer"/> is registered: the
    /// host did not call <c>AddTraxJwtAuth(configuration, environment)</c>.
    /// </exception>
    public static IEndpointConventionBuilder? MapTraxDevTokens(
        this IEndpointRouteBuilder endpoints,
        string pattern = DefaultPattern
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);

        var services = endpoints.ServiceProvider;
        if (services.GetService<IHostEnvironment>()?.IsDevelopment() != true)
            return null;

        var issuer =
            services.GetService<TraxDevTokenIssuer>()
            ?? throw new InvalidOperationException(
                "MapTraxDevTokens needs the Development token issuer, which "
                    + "AddTraxJwtAuth(configuration, environment) registers in Development."
            );

        return endpoints
            .MapPost(
                pattern,
                (TraxDevTokenRequest request) =>
                {
                    try
                    {
                        return Results.Ok(
                            new { token = issuer.Mint(request.Name, request.Roles ?? []) }
                        );
                    }
                    catch (ArgumentException ex)
                    {
                        return Results.BadRequest(new { error = ex.Message });
                    }
                }
            )
            .AllowAnonymous();
    }
}
