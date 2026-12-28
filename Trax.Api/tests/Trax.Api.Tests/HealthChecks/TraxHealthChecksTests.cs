using System.Net;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Trax.Scheduler.Extensions;

namespace Trax.Api.Tests.HealthChecks;

/// <summary>
/// <c>AddTraxHealthChecks</c> and <c>MapTraxHealthChecks</c>: a worker with no dispatcher answers
/// liveness, both paths are anonymous on a host that requires authentication everywhere else, and
/// each answers with the status alone.
/// </summary>
[TestFixture]
public class TraxHealthChecksTests
{
    [Test]
    public async Task A_worker_answers_liveness_anonymously()
    {
        await using var app = await StartAsync(_ => { });

        var (status, body) = await GetAsync(app, TraxHealthChecksExtensions.LivePath);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().Be("Healthy");
    }

    [Test]
    public async Task Readiness_runs_only_the_ready_checks_and_answers_with_the_status_alone()
    {
        await using var app = await StartAsync(checks =>
            checks.AddCheck(
                "runs",
                () =>
                    HealthCheckResult.Degraded(
                        "12 dead letters",
                        data: new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            ["deadLetters"] = 12,
                        }
                    ),
                tags: [TraxHealthChecksExtensions.ReadyTag]
            )
        );

        var (status, body) = await GetAsync(app, TraxHealthChecksExtensions.ReadyPath);
        status.Should().Be(HttpStatusCode.OK);
        body.Should().Be("Degraded", "an anonymous caller learns the status and nothing else");

        (await GetAsync(app, TraxHealthChecksExtensions.LivePath))
            .Body.Should()
            .Be("Healthy", "liveness does not run the readiness checks");
    }

    [Test]
    public async Task An_unhealthy_check_is_a_503_without_its_description()
    {
        await using var app = await StartAsync(checks =>
            checks.AddCheck(
                "database",
                () => HealthCheckResult.Unhealthy("Host=db;Password=secret"),
                tags: [TraxHealthChecksExtensions.ReadyTag]
            )
        );

        var (status, body) = await GetAsync(app, TraxHealthChecksExtensions.ReadyPath);

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        body.Should().Be("Unhealthy");
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(
        WebApplication app,
        string path
    )
    {
        using var response = await app.GetTestClient()
            .GetAsync(new Uri(path, UriKind.Relative), CancellationToken.None)
            .ConfigureAwait(false);
        return (
            response.StatusCode,
            await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false)
        );
    }

    private static async Task<WebApplication> StartAsync(Action<IHealthChecksBuilder> more)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        more(builder.Services.AddTraxHealthChecks());
        builder.Services.AddAuthentication();
        // Every endpoint requires an authenticated caller unless it says otherwise.
        builder
            .Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(
                new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .Build()
            );

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapTraxHealthChecks();
        await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
        return app;
    }
}
