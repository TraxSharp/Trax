using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Trax.Api.Auth.Jwt;

namespace Trax.Api.Tests.Auth;

/// <summary>
/// <c>AddTraxJwtAuth(configuration, environment)</c>: an identity provider from configuration
/// outside Development, a per-process token issuer in Development, and <c>MapTraxDevTokens</c>
/// serving it in Development only.
/// </summary>
[TestFixture]
public class DevTokenIssuerTests
{
    [Test]
    public async Task In_Development_a_minted_token_signs_in()
    {
        await using var app = await StartAsync(Environments.Development);
        var client = app.GetTestClient();

        using var minted = await client
            .PostAsJsonAsync(
                "/dev/token",
                new { name = "ada", roles = new[] { "staff" } },
                CancellationToken.None
            )
            .ConfigureAwait(false);
        minted.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = JsonDocument
            .Parse(
                await minted.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false)
            )
            .RootElement.GetProperty("token")
            .GetString();

        (await MeAsync(client, token).ConfigureAwait(false)).Should().Be("ada staff");
    }

    [Test]
    public async Task A_test_mints_through_the_same_issuer()
    {
        await using var app = await StartAsync(Environments.Development);
        var token = app.Services.GetRequiredService<TraxDevTokenIssuer>().Mint("lin");

        (await MeAsync(app.GetTestClient(), token).ConfigureAwait(false)).Should().Be("lin -");
    }

    [Test]
    public async Task A_token_from_another_process_is_refused()
    {
        await using var first = await StartAsync(Environments.Development);
        await using var second = await StartAsync(Environments.Development);
        var token = first.Services.GetRequiredService<TraxDevTokenIssuer>().Mint("ada", "staff");

        (await MeAsync(second.GetTestClient(), token).ConfigureAwait(false)).Should().Be("401");
    }

    [Test]
    public async Task A_name_or_role_that_is_not_plain_is_a_400()
    {
        await using var app = await StartAsync(Environments.Development);

        using var refused = await app.GetTestClient()
            .PostAsJsonAsync(
                "/dev/token",
                new { name = "ada", roles = new[] { "staff admin" } },
                CancellationToken.None
            )
            .ConfigureAwait(false);

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    public async Task Outside_Development_the_endpoint_is_not_mapped(string environment)
    {
        await using var app = await StartAsync(
            environment,
            new(StringComparer.Ordinal)
            {
                ["Auth:Authority"] = "https://login.example.com",
                ["Auth:Audience"] = "shop",
            }
        );

        using var response = await app.GetTestClient()
            .PostAsJsonAsync("/dev/token", new { name = "ada" }, CancellationToken.None)
            .ConfigureAwait(false);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        app.Services.GetService<TraxDevTokenIssuer>().Should().BeNull();
    }

    [TestCase("Auth:Authority")]
    [TestCase("Auth:Audience")]
    public async Task Outside_Development_a_missing_setting_throws(string missing)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Auth:Authority"] = "https://login.example.com",
            ["Auth:Audience"] = "shop",
        };
        settings.Remove(missing);

        var act = () => StartAsync(Environments.Production, settings);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage($"{missing} is not set*");
    }

    [Test]
    public async Task The_issuer_registered_for_another_environment_refuses_to_start()
    {
        // The host passed an environment other than its own: the issuer exists, the host runs as
        // Production, and the dev tokens are mapped.
        var act = () =>
            StartAsync(
                Environments.Production,
                settings: null,
                registerAs: Environments.Development
            );

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Production*");
    }

    private static async Task<string> MeAsync(HttpClient client, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client
            .SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
        return response.StatusCode == HttpStatusCode.OK
            ? await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false)
            : ((int)response.StatusCode).ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
    }

    private static async Task<WebApplication> StartAsync(
        string environment,
        Dictionary<string, string?>? settings = null,
        string? registerAs = null
    )
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = environment }
        );
        builder.WebHost.UseTestServer();
        // No Trax mediator here, so TraxCaller cannot be built; nothing in these tests asks for it.
        builder.Host.UseDefaultServiceProvider(o => o.ValidateOnBuild = false);
        builder.Configuration.AddInMemoryCollection(settings ?? []);
        builder.Services.AddTraxJwtAuth(
            builder.Configuration,
            registerAs is null ? builder.Environment : new NamedEnvironment(registerAs)
        );
        builder.Services.AddAuthorization();

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet(
                "/me",
                (HttpContext context) =>
                    context.User.Identity?.Name
                    + " "
                    + (context.User.IsInRole("staff") ? "staff" : "-")
            )
            .RequireAuthorization(JwtDefaults.PolicyName);
        app.MapTraxDevTokens();
        try
        {
            await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return app;
    }

    private sealed class NamedEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
