using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Trax.Api.Tests.Contracts;

namespace Trax.Api.Tests;

/// <summary>
/// An idempotency key is kept per caller, so a caller with no principal id has no answer kept:
/// a train anyone may run cannot be made idempotent, and a signed-in caller with no principal id
/// has each call run.
/// </summary>
public partial class AddContractSchemaTests
{
    [Test]
    public async Task An_idempotent_field_on_a_train_anyone_may_run_refuses_the_host_and_names_both()
    {
        var act = () =>
            StartAsync(c =>
                c.FromString(TrackerContract.Sdl)
                    .At(Path)
                    .Field("Query.server", f => f.Train<ITrackerServerTrain>())
                    .Field("Query.item", f => f.Train<ITrackerItemTrain>())
                    .Field(
                        "Mutation.fileWork",
                        f => f.Train<ITrackerOpenFileWorkTrain>().Idempotent("input.idempotencyKey")
                    )
            );

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*Mutation.fileWork*TrackerOpenFileWorkTrain*TraxAllowAnonymous*");
    }

    [Test]
    public async Task Two_callers_with_no_principal_id_sending_one_key_each_get_their_own_run()
    {
        await using var host = await StartAsync(
                Full,
                more: s =>
                    s.AddAuthentication(o =>
                        {
                            o.DefaultScheme = NamedOnly.SchemeName;
                            o.DefaultAuthenticateScheme = NamedOnly.SchemeName;
                            o.DefaultChallengeScheme = NamedOnly.SchemeName;
                        })
                        .AddScheme<AuthenticationSchemeOptions, NamedOnly>(
                            NamedOnly.SchemeName,
                            configureOptions: null
                        )
            )
            .ConfigureAwait(false);
        var before = TrackerAnswers.RunsOf<TrackerFileWork>();
        const string mutation = """
            mutation { fileWork(input: { idempotencyKey: "k-shared", title: "restock", kind: ISSUE }) { url runs } }
            """;

        var kim = await PostAsAsync(host, mutation, "kim").ConfigureAwait(false);
        var sam = await PostAsAsync(host, mutation, "sam").ConfigureAwait(false);

        TrackerAnswers
            .RunsOf<TrackerFileWork>()
            .Should()
            .Be(
                before + 2,
                "a caller with no principal id has no answer kept: " + sam.GetRawText()
            );
        sam.GetProperty("data")
            .GetProperty("fileWork")
            .GetProperty("runs")
            .GetInt32()
            .Should()
            .NotBe(kim.GetProperty("data").GetProperty("fileWork").GetProperty("runs").GetInt32());
    }

    private static async Task<JsonElement> PostAsAsync(
        WebApplication host,
        string query,
        string user
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = JsonContent.Create(new { query }),
        };
        request.Headers.Add(NamedOnly.Header, user);
        using var response = await host.GetTestClient()
            .SendAsync(request, CancellationToken.None)
            .ConfigureAwait(false);
        var text = await response
            .Content.ReadAsStringAsync(CancellationToken.None)
            .ConfigureAwait(false);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Signs a caller in by the name in a header, with no <c>trax:principal-id</c>.</summary>
    private sealed class NamedOnly(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "NamedOnly";

        public const string Header = "X-Name";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(
                Request.Headers[Header].ToString() is { Length: > 0 } name
                    ? AuthenticateResult.Success(
                        new AuthenticationTicket(
                            new ClaimsPrincipal(
                                new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], SchemeName)
                            ),
                            SchemeName
                        )
                    )
                    : AuthenticateResult.NoResult()
            );
    }
}
