using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Trax.Api.Auth.Jwt;

/// <summary>
/// Refuses to start a host outside Development when any JWT bearer scheme fetches its authority's
/// metadata and signing keys with <see cref="JwtBearerOptions.RequireHttpsMetadata"/> turned off,
/// which is what <see cref="JwtBuilder.AllowHttpMetadata"/> does. Over plain HTTP, whoever sits on
/// the path to the authority can serve their own keys, and the scheme then accepts the tokens they
/// sign. Registered by every <c>AddTraxJwtAuth</c> call. The OpenID Connect counterpart is
/// <c>HttpMetadataOidcEnvironmentValidator</c>.
/// </summary>
/// <remarks>
/// It reads each scheme's final <see cref="JwtBearerOptions"/>, after every configure and
/// post-configure step, so the flag is caught wherever it was turned off:
/// <see cref="JwtBuilder.AllowHttpMetadata"/>, <see cref="JwtBuilder.CustomizeBearerOptions"/>, or a
/// bearer scheme the host registered itself. A scheme with no <c>Authority</c> and no
/// <c>MetadataAddress</c> fetches nothing, so the flag means nothing there and is not checked.
/// </remarks>
internal sealed class HttpMetadataJwtEnvironmentValidator(
    IHostEnvironment environment,
    IAuthenticationSchemeProvider schemes,
    IOptionsMonitor<JwtBearerOptions> bearerOptions
) : StartupGate
{
    protected override async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment())
            return;

        foreach (var scheme in await schemes.GetAllSchemesAsync().ConfigureAwait(false))
        {
            if (!typeof(JwtBearerHandler).IsAssignableFrom(scheme.HandlerType))
                continue;

            var options = bearerOptions.Get(scheme.Name);
            if (
                options.RequireHttpsMetadata
                || (
                    string.IsNullOrEmpty(options.Authority)
                    && string.IsNullOrEmpty(options.MetadataAddress)
                )
            )
                continue;

            throw new InvalidOperationException(
                $"The JWT bearer scheme '{scheme.Name}' fetches its authority's metadata and "
                    + "signing keys without requiring HTTPS (AllowHttpMetadata(), or "
                    + "RequireHttpsMetadata = false), and the environment is "
                    + $"'{environment.EnvironmentName}'. That starts only in Development: over "
                    + "plain HTTP anyone on the path to the authority can substitute the keys. "
                    + "Serve the authority over HTTPS and remove AllowHttpMetadata()."
            );
        }
    }
}
