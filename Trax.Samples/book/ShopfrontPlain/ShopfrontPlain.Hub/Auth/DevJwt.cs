using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ShopfrontPlain.Auth;

// Tokens for Development only. The hub trusts this key in Development and nowhere else.
public static class DevJwt
{
    public const string Issuer = "shopfront-dev";
    public const string Audience = "shopfront";

    public static readonly ReadOnlyMemory<byte> Key = Encoding.UTF8.GetBytes(
        "shopfront-dev-signing-key-do-not-use-in-production"
    );

    public static string Mint(string user, string role, TimeProvider clock) =>
        new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = Audience,
                Subject = new ClaimsIdentity([
                    new Claim("sub", user),
                    new Claim("name", user),
                    new Claim("role", role),
                ]),
                Expires = clock.GetUtcNow().UtcDateTime.AddHours(1),
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(Key.ToArray()),
                    SecurityAlgorithms.HmacSha256
                ),
            }
        );
}
