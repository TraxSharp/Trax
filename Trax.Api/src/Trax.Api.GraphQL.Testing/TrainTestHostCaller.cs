using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Trax.Api.Auth;
using Trax.Api.Auth.Jwt;
using Trax.Mediator.Testing;

namespace Trax.Api.GraphQL.Testing;

/// <summary>
/// The caller of a train under test, registered once, as an authenticated request carries it: the
/// <see cref="TraxPrincipal"/> and <see cref="TraxCaller"/> a junction reads come from it, and so does anything the app
/// builds from them.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/testing/graphql-testing">SDK reference</seealso>
public static class TrainTestHostCaller
{
    /// <summary>
    /// Runs the host's trains as <paramref name="user"/> with <paramref name="roles"/>, signed in with Trax's JWT scheme,
    /// so the principal's id is <c>TraxJwt:{user}</c>, as a bearer token's caller's is.
    /// </summary>
    public static TrainTestHostBuilder As(
        this TrainTestHostBuilder host,
        string user,
        params string[] roles
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(user);
        ArgumentNullException.ThrowIfNull(roles);
        return host.As(new TraxPrincipal(user, user, roles), JwtDefaults.SchemeName);
    }

    /// <summary>
    /// Runs the host's trains as <paramref name="principal"/>, signed in with <paramref name="scheme"/>: its id becomes
    /// <c>{scheme}:{id}</c>, as the scheme's handler qualifies it.
    /// </summary>
    public static TrainTestHostBuilder As(
        this TrainTestHostBuilder host,
        TraxPrincipal principal,
        string scheme
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentException.ThrowIfNullOrEmpty(scheme);
        var user = principal.ToClaimsPrincipal(scheme);
        return host.Configure(services =>
        {
            services.AddTraxPrincipalAccessor();
            services.RemoveAll<IHttpContextAccessor>();
            services.AddSingleton<IHttpContextAccessor>(new CallerContextAccessor(user));
        });
    }
}
