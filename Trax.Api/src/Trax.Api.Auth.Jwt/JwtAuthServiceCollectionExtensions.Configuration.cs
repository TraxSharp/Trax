using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Trax.Api.Auth.Jwt;

public static partial class JwtAuthServiceCollectionExtensions
{
    /// <summary>The setting that names the identity provider outside Development.</summary>
    internal const string AuthoritySetting = "Auth:Authority";

    /// <summary>The setting that names the expected <c>aud</c>.</summary>
    internal const string AudienceSetting = "Auth:Audience";

    /// <summary>
    /// Registers the Trax JWT scheme from configuration, under <see cref="JwtDefaults.SchemeName"/>.
    /// Outside Development it validates tokens from the identity provider at
    /// <c>Auth:Authority</c> for the audience <c>Auth:Audience</c>, and throws when either is not
    /// set. In Development it registers a <see cref="TraxDevTokenIssuer"/> with a key made at
    /// random for this process and accepts only its tokens; <c>Auth:Authority</c> is not read
    /// there, and <c>Auth:Audience</c>, when set, is the tokens' audience.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The host's configuration.</param>
    /// <param name="environment">
    /// The host's environment. Only <c>Development</c> gets the issuer; any other name, including
    /// an unset one (which ASP.NET Core reads as Production), needs the authority.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The environment is not Development and <c>Auth:Authority</c> or <c>Auth:Audience</c> is not set.
    /// </exception>
    public static AuthenticationBuilder AddTraxJwtAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!environment.IsDevelopment())
            return services.AddTraxJwtAuth(
                Required(configuration, AuthoritySetting, environment),
                Required(configuration, AudienceSetting, environment)
            );

        var audience = configuration[AudienceSetting] is { Length: > 0 } configured
            ? configured
            : TraxDevTokenIssuer.DevelopmentAudience;
        var key = TraxDevTokenIssuer.NewKey();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new TraxDevTokenIssuer(
            audience,
            key,
            sp.GetRequiredService<TimeProvider>()
        ));
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, TraxDevTokenIssuerEnvironmentValidator>()
        );

        return services.AddTraxJwtAuth(jwt =>
            jwt.UseSymmetricKey(TraxDevTokenIssuer.DevelopmentIssuer, audience, key)
        );
    }

    private static string Required(
        IConfiguration configuration,
        string setting,
        IHostEnvironment environment
    ) =>
        configuration[setting] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException(
                $"{setting} is not set, and the environment is '{environment.EnvironmentName}'. "
                    + "Outside Development the host accepts tokens only from an identity provider: "
                    + $"set {AuthoritySetting} and {AudienceSetting}. The Development token issuer "
                    + "starts only in Development."
            );
}
