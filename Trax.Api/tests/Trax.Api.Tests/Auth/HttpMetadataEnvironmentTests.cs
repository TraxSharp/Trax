using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Trax.Api.Auth.Jwt;
using Trax.Api.Auth.Oidc;

namespace Trax.Api.Tests.Auth;

/// <summary>
/// A JWT bearer or OpenID Connect scheme that fetches its authority's metadata without requiring
/// HTTPS starts only in Development: over plain HTTP the signing keys can be substituted.
/// </summary>
[TestFixture]
public class HttpMetadataEnvironmentTests
{
    [TestCase("Production")]
    [TestCase("Staging")]
    public async Task A_JWT_scheme_with_AllowHttpMetadata_refuses_to_start_outside_Development(
        string env
    )
    {
        var act = () =>
            StartAsync(
                env,
                services =>
                    services.AddTraxJwtAuth(jwt =>
                        jwt.UseAuthority("http://idp.internal", "aud").AllowHttpMetadata()
                    )
            );

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage($"*'{JwtDefaults.SchemeName}'*HTTPS*'{env}'*Development*");
    }

    [Test]
    public async Task A_JWT_scheme_with_AllowHttpMetadata_starts_in_Development()
    {
        var act = () =>
            StartAsync(
                Environments.Development,
                services =>
                    services.AddTraxJwtAuth(jwt =>
                        jwt.UseAuthority("http://idp.internal", "aud").AllowHttpMetadata()
                    )
            );

        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task RequireHttpsMetadata_turned_off_through_CustomizeBearerOptions_refuses_to_start()
    {
        var act = () =>
            StartAsync(
                Environments.Production,
                services =>
                    services.AddTraxJwtAuth(
                        "second",
                        jwt =>
                            jwt.UseAuthority("https://idp.example.com", "aud")
                                .CustomizeBearerOptions(o => o.RequireHttpsMetadata = false)
                    )
            );

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*'second'*");
    }

    [Test]
    public async Task A_bearer_scheme_the_host_registered_itself_is_checked_too()
    {
        var act = () =>
            StartAsync(
                Environments.Production,
                services =>
                {
                    services.AddTraxJwtAuth(jwt =>
                        jwt.UseAuthority("https://idp.example.com", "aud")
                    );
                    services
                        .AddAuthentication()
                        .AddJwtBearer(
                            "host",
                            o =>
                            {
                                o.Authority = "http://idp.internal";
                                o.RequireHttpsMetadata = false;
                            }
                        );
                }
            );

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*'host'*");
    }

    [Test]
    public async Task A_scheme_with_an_explicit_key_and_no_authority_is_not_checked()
    {
        var act = () =>
            StartAsync(
                Environments.Production,
                services =>
                    services.AddTraxJwtAuth(jwt =>
                        jwt.UseSymmetricKey(
                                "iss",
                                "aud",
                                Encoding.UTF8.GetBytes("a-real-key-from-a-secret-store-0123")
                            )
                            .AllowHttpMetadata()
                    )
            );

        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task HTTPS_metadata_starts_in_Production()
    {
        var act = () =>
            StartAsync(
                Environments.Production,
                services =>
                {
                    services.AddTraxJwtAuth(jwt =>
                        jwt.UseAuthority("https://idp.example.com", "aud")
                    );
                    services.AddTraxOidcAuth("https://idp.example.com", "client");
                }
            );

        await act.Should().NotThrowAsync();
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    public async Task An_OIDC_scheme_with_AllowHttpMetadata_refuses_to_start_outside_Development(
        string env
    )
    {
        var act = () =>
            StartAsync(
                env,
                services =>
                    services.AddTraxOidcAuth(oidc =>
                        oidc.UseAuthority("http://idp.internal", "client").AllowHttpMetadata()
                    )
            );

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage($"*'{OidcDefaults.SchemeName}'*HTTPS*'{env}'*Development*");
    }

    [Test]
    public async Task An_OIDC_scheme_with_RequireHttpsMetadata_off_through_CustomizeOidcOptions_refuses_to_start()
    {
        var act = () =>
            StartAsync(
                Environments.Production,
                services =>
                    services.AddTraxOidcAuth(oidc =>
                        oidc.UseAuthority("https://idp.example.com", "client")
                            .CustomizeOidcOptions(o => o.RequireHttpsMetadata = false)
                    )
            );

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Test]
    public async Task An_OIDC_scheme_with_AllowHttpMetadata_starts_in_Development()
    {
        var act = () =>
            StartAsync(
                Environments.Development,
                services =>
                    services.AddTraxOidcAuth(oidc =>
                        oidc.UseAuthority("http://idp.internal", "client").AllowHttpMetadata()
                    )
            );

        await act.Should().NotThrowAsync();
    }

    private static async Task StartAsync(string environment, Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new Environment(environment));
        services.AddLogging();
        register(services);
        var provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            foreach (var hosted in provider.GetServices<IHostedService>())
                await hosted.StartAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
