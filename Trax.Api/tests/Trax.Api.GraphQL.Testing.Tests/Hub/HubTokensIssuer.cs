using Trax.Api.Auth.Jwt.Testing;
using Trax.Api.Tests.Hub;

namespace Trax.Api.GraphQL.Testing.Tests.Hub;

/// <summary>Mints the test hub's tokens, as the app's own issuer would.</summary>
internal static class HubTokensIssuer
{
    private static readonly TestTokenIssuer Issuer = TestTokenIssuer.Symmetric(
        HubTokens.Issuer,
        HubTokens.Audience,
        HubTokens.Key
    );

    public static string Mint(string user, IReadOnlyList<string> roles) =>
        Issuer.Mint(token =>
        {
            token.WithSubject(user);
            foreach (var role in roles)
                token.WithRole(role);
        });
}
