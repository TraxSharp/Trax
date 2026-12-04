using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Trax.Api.Auth.ApiKey;
using Trax.Api.Auth.Jwt;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Core.Extensions;
using static Trax.Api.Tests.Auth.SocketInterceptorTestHelpers;

namespace Trax.Api.Tests.Auth;

/// <summary>
/// A client that sends its token in <c>connection_init</c> as it sends it on HTTP,
/// <c>{ "authorization": "Bearer …" }</c>, authenticates the socket as one sending
/// <c>bearer</c> does. Ollo's client does, and its schema file says so.
/// </summary>
[TestFixture]
public class AuthorizationInConnectionInitTests
{
    private const string Issuer = "https://tracker.example";
    private const string Audience = "widgets";
    private static readonly byte[] Key = Encoding.UTF8.GetBytes(new string('k', 32));
    private static readonly byte[] OtherKey = Encoding.UTF8.GetBytes(new string('o', 32));

    private static TraxCompositeSocketInterceptor ApiKeysAndJwt()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTraxApiKeyAuth(keys =>
            keys.Add("kim-socket-key-0123456789abcdefghij", id: "kim")
        );
        services.AddTraxJwtAuth(jwt => jwt.UseSymmetricKey(Issuer, Audience, Key));
        return new TraxCompositeSocketInterceptor(
            new TraxApplicationServices(services.BuildServiceProvider())
        );
    }

    private static string Sign(byte[] key)
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        return new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(
                Issuer,
                Audience,
                [new Claim("sub", "kim")],
                now.AddMinutes(-1),
                now.AddMinutes(10),
                new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256)
            )
        );
    }

    [Test]
    public async Task A_bearer_token_under_authorization_is_accepted()
    {
        var (session, http) = NewSession();

        var status = await ApiKeysAndJwt()
            .OnConnectAsync(
                session,
                Payload(new { authorization = "Bearer " + Sign(Key) }),
                cancellationToken: CancellationToken.None
            );

        status.Accepted.Should().BeTrue();
        http.User.Identity.NotNull().IsAuthenticated.Should().BeTrue();
    }

    [Test]
    public async Task A_bearer_token_the_scheme_did_not_sign_is_refused()
    {
        var (session, _) = NewSession();

        var status = await ApiKeysAndJwt()
            .OnConnectAsync(
                session,
                Payload(new { authorization = "Bearer " + Sign(OtherKey) }),
                cancellationToken: CancellationToken.None
            );

        status.Accepted.Should().BeFalse();
    }

    [Test]
    public async Task Another_scheme_under_authorization_is_refused()
    {
        var (session, _) = NewSession();

        var status = await ApiKeysAndJwt()
            .OnConnectAsync(
                session,
                Payload(new { authorization = "Basic a2ltOnNlY3JldA==" }),
                cancellationToken: CancellationToken.None
            );

        status.Accepted.Should().BeFalse("only a Bearer credential is read from authorization");
    }
}
