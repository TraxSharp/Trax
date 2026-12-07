using Microsoft.IdentityModel.Tokens;
using Trax.Api.Auth.Jwt.Testing;

namespace Trax.Api.Auth.Jwt.Cognito.Issuer;

/// <summary>
/// Convenience extensions that pair a <see cref="TestJwksServer"/> with a
/// <see cref="CognitoTokenIssuer"/>. The extension ships in the testing package, which depends on
/// the issuer, so that a Cognito stand-in referencing <c>Trax.Api.Auth.Jwt.Cognito.Issuer</c>
/// does not ship the test JWKS server with it. It keeps the issuer's namespace, where it was
/// first published.
/// </summary>
/// <remarks>
/// NO WARRANTY. Trax auth is plumbing, not a security product. You are solely
/// responsible for securing systems that use it. See SECURITY-DISCLAIMER.md.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-auth/cognito-token-issuer">SDK reference</seealso>
public static class TestJwksServerCognitoExtensions
{
    /// <summary>
    /// Build a <see cref="CognitoTokenIssuer"/> wired to this server's
    /// current signing key and issuer URL. Tokens minted via the returned
    /// issuer validate against this server's JWKS.
    /// </summary>
    /// <param name="server">The JWKS server.</param>
    /// <param name="clock">
    /// Optional deterministic clock for tests. Defaults to
    /// <see cref="TimeProvider.System"/>.
    /// </param>
    public static CognitoTokenIssuer CreateCognitoIssuer(
        this TestJwksServer server,
        TimeProvider? clock = null
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        return new CognitoTokenIssuer(server.Issuer, server.SigningKey, clock);
    }
}
