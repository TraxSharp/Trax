using System.Net;
using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Api.Auth.Oidc;

namespace Trax.Api.Tests.Auth.Oidc;

/// <summary>
/// The OIDC session cookie a real host sets and reads: it is named with the <c>__Host-</c> prefix
/// and sent with <c>Path=/</c>, <c>Secure</c> and no <c>Domain</c>, and a session ends at its
/// absolute lifetime however recently its sliding expiration was renewed.
///
/// <para>Enforces <c>docs/adr/0047-an-oidc-session-is-bounded-and-carries-no-tokens.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0047-an-oidc-session-is-bounded-and-carries-no-tokens.md")]
[TestFixture]
public class OidcSessionTests
{
    private const string Adr = "docs/adr/0047-an-oidc-session-is-bounded-and-carries-no-tokens.md";

    [Test]
    public async Task The_session_cookie_is_a_host_only_secure_cookie_on_the_root_path()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var host = await StartAsync(clock);
        var client = host.GetTestClient();

        var signIn = await client.GetAsync("/signin");

        var setCookie = signIn.Headers.GetValues("Set-Cookie").Single();
        setCookie.Should().StartWith(OidcDefaults.CookieName + "=", Adr);
        setCookie.Should().ContainEquivalentOf("path=/;", Adr);
        setCookie.Should().ContainEquivalentOf("secure", Adr);
        setCookie.Should().NotContainEquivalentOf("domain=", Adr);
    }

    [Test]
    public async Task A_session_ends_at_its_absolute_lifetime_even_while_the_sliding_expiration_is_renewed()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var host = await StartAsync(clock);
        var client = host.GetTestClient();
        var cookie = CookieOf(await client.GetAsync("/signin"));

        // Seven hours in, past half the 8-hour sliding window: the cookie is renewed.
        clock.Advance(TimeSpan.FromHours(7));
        var renewedResponse = await SendAsync(client, cookie);
        renewedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        cookie = CookieOf(renewedResponse);

        // Thirteen hours in: the renewed cookie has not expired, but the session is past twelve.
        clock.Advance(TimeSpan.FromHours(6));
        (await SendAsync(client, cookie)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, Adr);
    }

    [Test]
    public async Task WithMaxSessionLifetime_shortens_the_session()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var host = await StartAsync(
            clock,
            oidc => oidc.WithMaxSessionLifetime(TimeSpan.FromHours(1))
        );
        var client = host.GetTestClient();
        var cookie = CookieOf(await client.GetAsync("/signin"));

        clock.Advance(TimeSpan.FromMinutes(59));
        (await SendAsync(client, cookie)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(2));
        (await SendAsync(client, cookie)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, Adr);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request).ConfigureAwait(false);
    }

    // The name=value pair of the session cookie a response sets.
    private static string CookieOf(HttpResponseMessage response) =>
        response
            .Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith(OidcDefaults.CookieName + "=", StringComparison.Ordinal))
            .Split(';')[0];

    private static async Task<IHost> StartAsync(
        TimeProvider clock,
        Action<OidcBuilder>? configure = null
    )
    {
        var host = new HostBuilder()
            .UseEnvironment(Environments.Production)
            .ConfigureWebHost(web =>
                web.UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddSingleton(clock);
                        services.AddRouting();
                        services.AddTraxOidcAuth(oidc =>
                        {
                            oidc.UseAuthority("https://login.example.com", "client-id");
                            configure?.Invoke(oidc);
                        });
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseAuthentication();
                        app.UseAuthorization();
                        app.UseEndpoints(endpoints =>
                        {
                            endpoints.MapGet(
                                "/signin",
                                (HttpContext context) =>
                                    context.SignInAsync(
                                        OidcDefaults.CookieSchemeName,
                                        new ClaimsPrincipal(
                                            new ClaimsIdentity(
                                                [new Claim(ClaimTypes.Name, "alice")],
                                                OidcDefaults.SchemeName
                                            )
                                        )
                                    )
                            );
                            endpoints
                                .MapGet("/me", () => "ok")
                                .RequireAuthorization(OidcDefaults.PolicyName);
                        });
                    })
            )
            .Build();
        await host.StartAsync().ConfigureAwait(false);
        return host;
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
