using Microsoft.Extensions.Hosting;

namespace Trax.Api.Auth.Jwt;

/// <summary>
/// Refuses to start a host outside Development that holds a <see cref="TraxDevTokenIssuer"/>.
/// <c>AddTraxJwtAuth(configuration, environment)</c> registers one only when the environment it is
/// given is Development; this catches a host that passed an environment other than its own. A host
/// with no environment registered counts as Production.
/// </summary>
internal sealed class TraxDevTokenIssuerEnvironmentValidator(
    IHostEnvironment? environment = null,
    TraxDevTokenIssuer? issuer = null
) : StartupGate
{
    protected override Task CheckAsync(CancellationToken cancellationToken)
    {
        if (issuer is null || environment?.IsDevelopment() == true)
            return Task.CompletedTask;

        throw new InvalidOperationException(
            "The Development token issuer is registered, and the environment is "
                + $"'{environment?.EnvironmentName ?? "(none)"}'. It mints a token for any name "
                + "and role, so it starts only in Development. Pass the host's own environment to "
                + "AddTraxJwtAuth(configuration, environment), and set Auth:Authority and "
                + "Auth:Audience for the identity provider."
        );
    }
}
