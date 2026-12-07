using System.Security.Claims;
using AwesomeAssertions;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Trax.Api.Auth;
using Trax.Api.GraphQL.Authorization;
using Trax.Api.GraphQL.Configuration;
using Trax.Core.Extensions;

namespace Trax.Api.Tests;

/// <summary>
/// Direct unit coverage for <see cref="TraxHttpAuthenticationInterceptor"/> when no endpoint policy is set.
/// The interceptor populates <c>HttpContext.User</c> by walking the schemes the Trax auth
/// packages registered (the ones <c>TraxAuthPolicy</c> names); the E2E suite proves the happy
/// path against real HC infrastructure, while these tests pin the branches around it — the
/// short-circuit when the request is already authenticated, the silent no-op when no scheme
/// matches the inbound credentials, and a host scheme outside <c>TraxAuthPolicy</c> never being
/// tried.
///
/// <para>Enforces <c>docs/adr/0010-a-scheme-policy-requires-its-scheme.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0010-a-scheme-policy-requires-its-scheme.md")]
[TestFixture]
public class TraxHttpAuthenticationInterceptorTests
{
    [Test]
    public async Task OnCreateAsync_UserAlreadyAuthenticated_DoesNotWalkSchemes()
    {
        // Upstream middleware (e.g. endpoint-level RequireAuthorization or a
        // default-scheme UseAuthentication() pass) has already authenticated
        // the request. The interceptor must NOT walk schemes again — doing so
        // would double-authenticate, potentially overwriting a richer principal
        // with one from a fall-through scheme.
        var httpContext = BuildHttpContext(
            ["schemeA"],
            authenticatedAs: new ClaimsPrincipal(
                new ClaimsIdentity(
                    new[] { new Claim(ClaimTypes.Name, "alice") },
                    authenticationType: "preauth"
                )
            )
        );

        var sut = new TraxHttpAuthenticationInterceptor(NoEndpointPolicy);

        await sut.OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        await httpContext
            .RequestServices.GetRequiredService<IAuthenticationService>()
            .DidNotReceive()
            .AuthenticateAsync(Arg.Any<HttpContext>(), Arg.Any<string>());
        httpContext.User.Identity.NotNull().Name.Should().Be("alice");
        httpContext.User.Identity.AuthenticationType.Should().Be("preauth");
    }

    [Test]
    public async Task OnCreateAsync_NoSchemeSucceeds_LeavesUserAnonymous()
    {
        // None of the registered schemes recognise the request's credentials
        // (e.g. an anonymous request, or a request whose Bearer token does not
        // match any configured issuer). The interceptor must finish with the
        // anonymous principal intact so HC's @authorize directive can reject
        // the request on its own terms — not crash trying to read a partial
        // half-authenticated principal.
        var httpContext = BuildHttpContext(["schemeA", "schemeB"], authenticatedAs: null);

        var sut = new TraxHttpAuthenticationInterceptor(NoEndpointPolicy);

        await sut.OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        httpContext
            .User.Identity.NotNull()
            .IsAuthenticated.Should()
            .BeFalse(
                "a request no scheme authenticates stays anonymous, per docs/adr/0010-a-scheme-policy-requires-its-scheme.md"
            );
    }

    [Test]
    public async Task OnCreateAsync_FirstSchemeSucceeds_AssignsItsPrincipalAndStopsWalking()
    {
        // Two schemes are registered; the first one returns a successful
        // ticket. The interceptor must assign that principal and stop —
        // continuing into the second scheme could overwrite the principal
        // and would also waste cycles (e.g. JWT validation against a JWKS).
        var winningPrincipal = new ClaimsPrincipal(
            new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.Name, "winner") },
                authenticationType: "schemeA"
            )
        );

        var httpContext = BuildHttpContext(
            ["schemeA", "schemeB"],
            authenticatedAs: null,
            successPrincipalForScheme: ("schemeA", winningPrincipal)
        );

        var sut = new TraxHttpAuthenticationInterceptor(NoEndpointPolicy);

        await sut.OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        httpContext.User.Identity.NotNull().Name.Should().Be("winner");
        httpContext.User.Identity.AuthenticationType.Should().Be("schemeA");
    }

    [Test]
    public async Task OnCreateAsync_AHostSchemeOutsideTraxAuthPolicy_IsNotTried()
    {
        // The host registered "cookies" for its own routes, and it would authenticate this
        // request. It is not a Trax scheme, so it must not authenticate a GraphQL caller.
        var hostPrincipal = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "mallory")],
                authenticationType: "cookies"
            )
        );
        var httpContext = BuildHttpContext(
            ["schemeA"],
            authenticatedAs: null,
            successPrincipalForScheme: ("cookies", hostPrincipal)
        );

        await new TraxHttpAuthenticationInterceptor(NoEndpointPolicy).OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        httpContext
            .User.Identity.NotNull()
            .IsAuthenticated.Should()
            .BeFalse(
                "only the schemes TraxAuthPolicy names are tried, per docs/adr/0010-a-scheme-policy-requires-its-scheme.md"
            );
        await httpContext
            .RequestServices.GetRequiredService<IAuthenticationService>()
            .DidNotReceive()
            .AuthenticateAsync(Arg.Any<HttpContext>(), "cookies");
    }

    [Test]
    public async Task OnCreateAsync_NoTraxScheme_TriesNothing()
    {
        var hostPrincipal = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "mallory")],
                authenticationType: "cookies"
            )
        );
        var httpContext = BuildHttpContext(
            traxSchemes: null,
            authenticatedAs: null,
            successPrincipalForScheme: ("cookies", hostPrincipal)
        );

        await new TraxHttpAuthenticationInterceptor(NoEndpointPolicy).OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        httpContext.User.Identity.NotNull().IsAuthenticated.Should().BeFalse();
    }

    [Test]
    public async Task OnCreateAsync_UserWithNoIdentity_WalksTheSchemes()
    {
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "bob")], authenticationType: "schemeA")
        );
        var httpContext = BuildHttpContext(
            ["schemeA"],
            authenticatedAs: new ClaimsPrincipal(),
            successPrincipalForScheme: ("schemeA", principal)
        );

        await new TraxHttpAuthenticationInterceptor(NoEndpointPolicy).OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        httpContext.User.Identity.NotNull().Name.Should().Be("bob");
    }

    [Test]
    public async Task OnCreateAsync_EndpointPolicyNamingNoScheme_AuthenticatesWithAnyScheme()
    {
        // A policy that names no scheme leaves the choice to the Trax schemes, as ASP.NET
        // Core's default scheme would, so the first one that authenticates the request wins.
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "carol")], authenticationType: "schemeA")
        );
        var httpContext = BuildHttpContext(
            ["schemeA"],
            authenticatedAs: null,
            successPrincipalForScheme: ("schemeA", principal),
            policy: p => p.RequireAuthenticatedUser()
        );

        await new TraxHttpAuthenticationInterceptor(EndpointPolicyNamed("SignedIn")).OnCreateAsync(
            httpContext,
            Substitute.For<IRequestExecutor>(),
            OperationRequestBuilder.New(),
            CancellationToken.None
        );

        httpContext
            .User.Identity.NotNull()
            .Name.Should()
            .Be("carol", "per docs/adr/0010-a-scheme-policy-requires-its-scheme.md");
    }

    [Test]
    public async Task OnCreateAsync_EndpointPolicyNotRegistered_Throws()
    {
        var httpContext = BuildHttpContext(["schemeA"], authenticatedAs: null, policy: null);

        var act = () =>
            new TraxHttpAuthenticationInterceptor(EndpointPolicyNamed("Missing"))
                .OnCreateAsync(
                    httpContext,
                    Substitute.For<IRequestExecutor>(),
                    OperationRequestBuilder.New(),
                    CancellationToken.None
                )
                .AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*'Missing'*");
    }

    private static GraphQLConfiguration EndpointPolicyNamed(string policy) =>
        new Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder.TraxGraphQLBuilder(
            new ServiceCollection()
        )
            .RequireAuthorization(policy)
            .Build();

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Builds an HttpContext wired with an IAuthenticationService whose
    /// AuthenticateAsync produces either NoResult (for every scheme) or a
    /// successful ticket only for a named scheme.
    /// </summary>
    private static readonly GraphQLConfiguration NoEndpointPolicy = new([], [], [], []);

    private static HttpContext BuildHttpContext(
        string[]? traxSchemes,
        ClaimsPrincipal? authenticatedAs,
        (string Scheme, ClaimsPrincipal Principal)? successPrincipalForScheme = null,
        Action<Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder>? policy = null
    )
    {
        var ctx = new DefaultHttpContext();
        if (authenticatedAs is not null)
            ctx.User = authenticatedAs;

        var authService = Substitute.For<IAuthenticationService>();
        if (successPrincipalForScheme is { } match)
        {
            authService
                .AuthenticateAsync(ctx, match.Scheme)
                .Returns(
                    AuthenticateResult.Success(
                        new AuthenticationTicket(match.Principal, match.Scheme)
                    )
                );
        }
        // All other scheme names return NoResult — the default for a substitute
        // returns null which IAuthenticationService.AuthenticateAsync interprets
        // as failure, but to keep the path explicit we wire NoResult for any
        // unhandled scheme name.
        authService
            .AuthenticateAsync(ctx, Arg.Any<string>())
            .Returns(callInfo =>
            {
                if (
                    successPrincipalForScheme is { } m
                    && string.Equals(callInfo.ArgAt<string>(1), m.Scheme, StringComparison.Ordinal)
                )
                    return Task.FromResult(
                        AuthenticateResult.Success(new AuthenticationTicket(m.Principal, m.Scheme))
                    );
                return Task.FromResult(AuthenticateResult.NoResult());
            });

        var services = new ServiceCollection();
        services.AddSingleton(authService);
        services.AddAuthorizationCore(o =>
        {
            if (policy is not null)
                o.AddPolicy("SignedIn", policy);
            if (traxSchemes is not null)
                o.AddPolicy(
                    TraxAuthClaimTypes.TraxAuthPolicy,
                    p => p.AddAuthenticationSchemes(traxSchemes).RequireAuthenticatedUser()
                );
        });
        ctx.RequestServices = services.BuildServiceProvider();
        return ctx;
    }
}
