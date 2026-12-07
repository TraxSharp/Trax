namespace Trax.Api.Auth.Jwt.Cognito;

/// <summary>
/// Selects which Cognito token shapes <see cref="CognitoJwtBuilderExtensions.UseCognito(JwtBuilder, string, string, string, CognitoTokenUse)"/>
/// configures the validator to accept.
/// </summary>
/// <remarks>
/// Cognito issues both ID tokens (audience in <c>aud</c>) and access tokens
/// (audience in <c>client_id</c>). <c>UseCognito</c> accepts access tokens unless told
/// otherwise: an ID token is issued to a client to say who signed in, not to authorize calls to
/// an API.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-auth/use-cognito">SDK reference</seealso>
public enum CognitoTokenUse
{
    /// <summary>Accept Cognito ID tokens (audience claim: <c>aud</c>).</summary>
    Id,

    /// <summary>Accept Cognito access tokens (audience claim: <c>client_id</c>). The default.</summary>
    Access,

    /// <summary>Accept both shapes.</summary>
    IdAndAccess,
}
