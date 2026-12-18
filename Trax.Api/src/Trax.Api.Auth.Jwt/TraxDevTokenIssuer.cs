using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Trax.Api.Auth.Jwt;

/// <summary>
/// The Development sign-in <c>AddTraxJwtAuth(configuration, environment)</c> registers: an issuer
/// whose HMAC key is made at random when the process starts, so a token it mints is accepted by
/// this process only and by nothing after it. <c>MapTraxDevTokens</c> serves it; a test resolves it
/// from the host's services and mints through it.
/// </summary>
/// <remarks>
/// It exists only in Development. Its key carries <c>do-not-use-in-production</c>, so a host that
/// registers it anywhere else is refused at startup twice over: by
/// <c>TraxDevTokenIssuerEnvironmentValidator</c> and by the demo-key check every
/// <c>AddTraxJwtAuth</c> call registers.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-auth/add-trax-jwt-auth">SDK reference</seealso>
public sealed class TraxDevTokenIssuer
{
    /// <summary>The <c>iss</c> of every token the Development issuer mints.</summary>
    public const string DevelopmentIssuer = "trax-dev";

    /// <summary>The <c>aud</c> of every token when <c>Auth:Audience</c> is not set.</summary>
    public const string DevelopmentAudience = "trax-dev";

    /// <summary>How long a minted token is good for.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private const int MaxRoles = 16;

    private readonly byte[] _key;
    private readonly TimeProvider _clock;

    internal TraxDevTokenIssuer(string audience, byte[] key, TimeProvider clock)
    {
        Audience = audience;
        _key = key;
        _clock = clock;
    }

    /// <summary>The <c>iss</c> of every token, <see cref="DevelopmentIssuer"/>.</summary>
    public string Issuer => DevelopmentIssuer;

    /// <summary>The <c>aud</c> of every token: <c>Auth:Audience</c>, or <see cref="DevelopmentAudience"/>.</summary>
    public string Audience { get; }

    /// <summary>
    /// A token for <paramref name="name"/> carrying <paramref name="roles"/>, good for
    /// <see cref="Lifetime"/>. The name becomes <c>sub</c> and <c>name</c>, each role a <c>role</c>
    /// claim.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The name or a role is not 1 to 64 letters, digits, dashes or underscores, or there are more
    /// than 16 roles.
    /// </exception>
    public string Mint(string name, params string[] roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        if (!IsPlainName(name))
            throw new ArgumentException(
                "A name is 1 to 64 letters, digits, dashes or underscores.",
                nameof(name)
            );

        var roleList = roles.Distinct(StringComparer.Ordinal).ToList();
        if (roleList.Count > MaxRoles || !roleList.TrueForAll(IsPlainName))
            throw new ArgumentException(
                $"At most {MaxRoles} roles, each 1 to 64 letters, digits, dashes or underscores.",
                nameof(roles)
            );

        List<Claim> claims = [new("sub", name), new("name", name)];
        claims.AddRange(roleList.Select(role => new Claim("role", role)));

        return new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = Audience,
                Subject = new ClaimsIdentity(claims),
                Expires = _clock.GetUtcNow().UtcDateTime.Add(Lifetime),
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(_key),
                    SecurityAlgorithms.HmacSha256
                ),
            }
        );
    }

    /// <summary>
    /// A fresh key: the demo marker, so no host starts with it outside Development, then 32
    /// random bytes, so no two processes share it.
    /// </summary>
    internal static byte[] NewKey() =>
        [
            .. Encoding.UTF8.GetBytes("trax-dev-" + JwtBuilder.DemoKeyMarker + "-"),
            .. RandomNumberGenerator.GetBytes(32),
        ];

    private static bool IsPlainName(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= 64
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
