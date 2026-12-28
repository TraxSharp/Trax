namespace Trax.Api.Auth.Jwt;

/// <summary>What <c>MapTraxDevTokens</c> reads: a name and the roles to give it.</summary>
internal sealed record TraxDevTokenRequest(string Name, string[]? Roles);
