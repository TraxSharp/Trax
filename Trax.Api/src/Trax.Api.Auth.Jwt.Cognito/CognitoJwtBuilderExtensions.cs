using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Trax.Api.Auth.Jwt.Cognito;

/// <summary>
/// Builder helpers that wire <see cref="JwtBuilder"/> to validate tokens
/// from an Amazon Cognito user pool.
/// </summary>
/// <remarks>
/// NO WARRANTY. Trax auth is plumbing, not a security product. You are solely
/// responsible for securing systems that use it. See SECURITY-DISCLAIMER.md.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-auth/use-cognito">SDK reference</seealso>
public static class CognitoJwtBuilderExtensions
{
    /// <summary>
    /// Configures the JWT builder for an Amazon Cognito user pool. Sets the
    /// authority to <c>https://cognito-idp.{region}.amazonaws.com/{userPoolId}</c>,
    /// the audience to <paramref name="clientId"/>, and an
    /// <c>AudienceValidator</c> that accepts access tokens (<c>client_id</c> claim),
    /// ID tokens (<c>aud</c> claim) or both, depending on <paramref name="tokenUse"/>,
    /// and validates the <c>token_use</c> claim itself.
    /// </summary>
    /// <remarks>
    /// Where <paramref name="tokenUse"/> admits access tokens, a token carrying
    /// <c>client_id</c> but no <c>token_use</c> is rejected: Cognito always stamps
    /// <c>token_use</c> on an access token, so its absence means the token is not one.
    /// A token carrying neither claim is unaffected, which leaves a symmetric-key
    /// issuer configured on the same builder working as before.
    /// </remarks>
    /// <param name="builder">The JWT builder.</param>
    /// <param name="region">AWS region of the user pool, e.g. <c>us-east-1</c>.</param>
    /// <param name="userPoolId">User pool identifier, e.g. <c>us-east-1_AbCdEfGhI</c>.</param>
    /// <param name="clientId">App client id registered on the pool.</param>
    /// <param name="tokenUse">
    /// Which token shapes to accept. Defaults to <see cref="CognitoTokenUse.Access"/>: an ID
    /// token proves who signed in to the client it was issued to, and is not meant as an API
    /// credential. Pass <see cref="CognitoTokenUse.IdAndAccess"/> or <see cref="CognitoTokenUse.Id"/>
    /// to accept ID tokens as well.
    /// </param>
    public static JwtBuilder UseCognito(
        this JwtBuilder builder,
        string region,
        string userPoolId,
        string clientId,
        CognitoTokenUse tokenUse = CognitoTokenUse.Access
    ) => builder.UseCognito(region, userPoolId, clientId, tokenUse, TimeProvider.System);

    /// <summary>
    /// Configures the JWT builder for an Amazon Cognito user pool, as
    /// <see cref="UseCognito(JwtBuilder, string, string, string, CognitoTokenUse)"/> does, with the
    /// token lifetime checked against <paramref name="clock"/>.
    /// </summary>
    /// <param name="builder">The JWT builder.</param>
    /// <param name="region">AWS region of the user pool, e.g. <c>us-east-1</c>.</param>
    /// <param name="userPoolId">User pool identifier, e.g. <c>us-east-1_AbCdEfGhI</c>.</param>
    /// <param name="clientId">App client id registered on the pool.</param>
    /// <param name="tokenUse">Which token shapes to accept.</param>
    /// <param name="clock">The clock a token's <c>nbf</c> and <c>exp</c> are compared with.</param>
    public static JwtBuilder UseCognito(
        this JwtBuilder builder,
        string region,
        string userPoolId,
        string clientId,
        CognitoTokenUse tokenUse,
        TimeProvider clock
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        ArgumentException.ThrowIfNullOrWhiteSpace(userPoolId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        var authority = $"https://cognito-idp.{region}.amazonaws.com/{userPoolId}";
        builder.UseAuthority(authority, clientId);

        builder.CustomizeTokenValidation(tvp =>
        {
            tvp.AudienceValidator = (audiences, token, _) =>
                AcceptsAudience(audiences, token, clientId, tokenUse);

            // Enforce token_use to match the configured selection. The
            // signature/issuer/audience checks above don't otherwise
            // distinguish id from access tokens.
            var existingLifetime = tvp.LifetimeValidator;
            tvp.LifetimeValidator = (notBefore, expires, token, parameters) =>
            {
                if (
                    existingLifetime is not null
                    && !existingLifetime(notBefore, expires, token, parameters)
                )
                    return false;

                if (token is JsonWebToken jwt && !TokenUseAdmits(jwt, tokenUse))
                    return false;

                // Fall back to the default lifetime validator (exp/nbf check).
                if (expires is null)
                    return false;
                var now = clock.GetUtcNow().UtcDateTime;
                var skew = parameters.ClockSkew;
                if (notBefore is { } nbf && nbf > now + skew)
                    return false;
                return expires.Value > now - skew;
            };
        });

        return builder;
    }

    /// <summary>
    /// Restricts the claims a validated token carries into the principal resolver to the ones
    /// <see cref="CognitoJwtPrincipalResolver"/> reads an identity, a display name, roles and the
    /// identity provider from, plus <paramref name="claimTypes"/>. Every other claim is dropped
    /// before the resolver runs, so it never reaches <see cref="TraxPrincipal.Claims"/>.
    /// </summary>
    /// <remarks>
    /// Without this call every claim the token carries is forwarded, including <c>email</c> and the
    /// <c>custom:*</c> attributes a user can often write themselves. A name matches the claim's
    /// type as the token spells it (<c>email</c>) and as the bearer handler maps it
    /// (<see cref="ClaimTypes.Email"/>). Calling it again adds to the list. It applies to whichever
    /// resolver the scheme uses.
    /// </remarks>
    /// <param name="builder">The JWT builder.</param>
    /// <param name="claimTypes">The claim types to forward, such as <c>email_verified</c> or <c>custom:tenant</c>.</param>
    public static JwtBuilder ForwardOnlyCognitoClaims(
        this JwtBuilder builder,
        params string[] claimTypes
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(claimTypes);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claimType in claimTypes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(claimType, nameof(claimTypes));
            allowed.Add(claimType);
        }

        builder.CustomizeBearerOptions(options =>
        {
            options.Events ??= new JwtBearerEvents();
            var next = options.Events.OnTokenValidated;
            options.Events.OnTokenValidated = context =>
            {
                if (context.Principal is { } principal)
                    context.Principal = KeepClaims(principal, allowed);
                return next(context);
            };
        });

        return builder;
    }

    // The principal with only the claims the resolver reads for itself and the ones the host allowed.
    private static ClaimsPrincipal KeepClaims(ClaimsPrincipal principal, HashSet<string> allowed)
    {
        var identities = principal.Identities.Select(identity => new ClaimsIdentity(
            identity.Claims.Where(claim => Keeps(claim, allowed)),
            identity.AuthenticationType,
            identity.NameClaimType,
            identity.RoleClaimType
        ));
        return new ClaimsPrincipal(identities);
    }

    private static bool Keeps(Claim claim, HashSet<string> allowed)
    {
        if (
            CognitoJwtPrincipalResolver.ReservedClaimTypes.Contains(claim.Type)
            || allowed.Contains(claim.Type)
        )
            return true;

        // A claim the bearer handler renamed (email to ClaimTypes.Email) remembers its name in the token.
        return claim.Properties.TryGetValue(ShortClaimTypeProperty, out var shortName)
            && (
                CognitoJwtPrincipalResolver.ReservedClaimTypes.Contains(shortName)
                || allowed.Contains(shortName)
            );
    }

    private const string ShortClaimTypeProperty =
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claimproperties/ShortTypeName";

    // The id shape names the client in aud, the access shape in client_id; each is accepted when tokenUse admits it.
    private static bool AcceptsAudience(
        IEnumerable<string> audiences,
        Microsoft.IdentityModel.Tokens.SecurityToken token,
        string clientId,
        CognitoTokenUse tokenUse
    )
    {
        var acceptId = tokenUse == CognitoTokenUse.Id || tokenUse == CognitoTokenUse.IdAndAccess;
        var acceptAccess =
            tokenUse == CognitoTokenUse.Access || tokenUse == CognitoTokenUse.IdAndAccess;

        if (acceptId && audiences.Any(a => string.Equals(a, clientId, StringComparison.Ordinal)))
            return true;

        if (acceptAccess && token is JsonWebToken jwt)
        {
            var claim = jwt.Claims.FirstOrDefault(c =>
                string.Equals(c.Type, CognitoDefaults.ClientId, StringComparison.Ordinal)
            );
            if (claim is not null && string.Equals(claim.Value, clientId, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    // Whether the token's token_use claim fits the configured selection; false fails the token closed.
    private static bool TokenUseAdmits(JsonWebToken jwt, CognitoTokenUse tokenUse)
    {
        var use = jwt
            .Claims.FirstOrDefault(c =>
                string.Equals(c.Type, CognitoDefaults.TokenUse, StringComparison.Ordinal)
            )
            ?.Value;

        if (
            tokenUse == CognitoTokenUse.Id
            && use is not null
            && !string.Equals(use, CognitoDefaults.TokenUseId, StringComparison.Ordinal)
        )
            return false;

        if (
            tokenUse == CognitoTokenUse.Access
            && use is not null
            && !string.Equals(use, CognitoDefaults.TokenUseAccess, StringComparison.Ordinal)
        )
            return false;

        // A client_id claim is what makes a token the access shape, and Cognito always
        // stamps token_use on one. Its absence therefore means the token is not
        // something Cognito issued in that shape, so admitting it on the strength of
        // client_id alone — which is exactly what the AudienceValidator's access branch
        // above does — would accept a token nothing has vouched for. Fail closed.
        //
        // Scoped to client_id on purpose: a token carrying neither claim is not being
        // presented as an access token at all, and the internal HS256 issuer mints
        // precisely that, so requiring token_use of it would break a path that has
        // nothing to do with Cognito.
        var acceptsAccessShape =
            tokenUse == CognitoTokenUse.Access || tokenUse == CognitoTokenUse.IdAndAccess;

        if (
            acceptsAccessShape
            && use is null
            && jwt.Claims.Any(c =>
                string.Equals(c.Type, CognitoDefaults.ClientId, StringComparison.Ordinal)
            )
        )
            return false;
        return true;
    }
}
