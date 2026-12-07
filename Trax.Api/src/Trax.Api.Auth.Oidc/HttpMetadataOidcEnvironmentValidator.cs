using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Trax.Api.Auth.Oidc;

/// <summary>
/// Refuses to start a host outside Development when any OpenID Connect scheme fetches its
/// provider's metadata and signing keys with <see cref="OpenIdConnectOptions.RequireHttpsMetadata"/>
/// turned off, which is what <see cref="OidcBuilder.AllowHttpMetadata"/> does. Over plain HTTP,
/// whoever sits on the path to the provider can serve their own keys and endpoints, and the scheme
/// then signs in whoever they say. Registered by <c>AddTraxOidcAuth</c>. The JWT bearer
/// counterpart is <c>HttpMetadataJwtEnvironmentValidator</c>.
/// </summary>
/// <remarks>
/// It reads each scheme's final <see cref="OpenIdConnectOptions"/>, after every configure and
/// post-configure step, so the flag is caught wherever it was turned off:
/// <see cref="OidcBuilder.AllowHttpMetadata"/>, <see cref="OidcBuilder.CustomizeOidcOptions"/>, or
/// a scheme the host registered itself. A scheme with no <c>Authority</c> and no
/// <c>MetadataAddress</c> fetches nothing, so the flag is not checked there.
/// </remarks>
internal sealed class HttpMetadataOidcEnvironmentValidator(
    IHostEnvironment environment,
    IAuthenticationSchemeProvider schemes,
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions
) : StartupGate
{
    protected override async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment())
            return;

        foreach (var scheme in await schemes.GetAllSchemesAsync().ConfigureAwait(false))
        {
            if (!typeof(OpenIdConnectHandler).IsAssignableFrom(scheme.HandlerType))
                continue;

            var options = oidcOptions.Get(scheme.Name);
            if (
                options.RequireHttpsMetadata
                || (
                    string.IsNullOrEmpty(options.Authority)
                    && string.IsNullOrEmpty(options.MetadataAddress)
                )
            )
                continue;

            throw new InvalidOperationException(
                $"The OpenID Connect scheme '{scheme.Name}' fetches its provider's metadata and "
                    + "signing keys without requiring HTTPS (AllowHttpMetadata(), or "
                    + "RequireHttpsMetadata = false), and the environment is "
                    + $"'{environment.EnvironmentName}'. That starts only in Development: over "
                    + "plain HTTP anyone on the path to the provider can substitute the keys. "
                    + "Serve the provider over HTTPS and remove AllowHttpMetadata()."
            );
        }
    }
}
