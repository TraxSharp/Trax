using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.Tests.Contracts;

namespace Trax.Api.Tests;

/// <summary>
/// An idempotent contract mutation runs its train once per caller and key, even when the first
/// caller goes away before the run ends.
/// </summary>
public partial class AddContractSchemaTests
{
    private const string FileWork = """
        mutation { fileWork(input: { idempotencyKey: "k-held", title: "restock", kind: ISSUE }) { url runs } }
        """;

    [Test]
    public async Task A_run_whose_first_caller_went_away_answers_the_retry_and_runs_once()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IHttpContextAccessor? accessor = null;
        bool? signedInAfterHold = null;
        // The train is held until the first caller has gone and its request has ended, then
        // looks at who it runs for.
        TrackerAnswers.Hold<TrackerFileWork>(async () =>
        {
            started.TrySetResult();
            await release
                .Task.WaitAsync(
                    TimeSpan.FromSeconds(10),
                    TimeProvider.System,
                    CancellationToken.None
                )
                .ConfigureAwait(false);
            signedInAfterHold = accessor?.HttpContext?.User.Identity?.IsAuthenticated;
        });
        var scopeEnded = new RequestScopeEnded();
        try
        {
            await using var host = await StartWatchingScopesAsync(scopeEnded).ConfigureAwait(false);
            accessor = host.Services.GetRequiredService<IHttpContextAccessor>();
            var before = TrackerAnswers.RunsOf<TrackerFileWork>();

            await LeaveMidRunAsync(host, started.Task, scopeEnded.Task).ConfigureAwait(false);
            release.TrySetResult();

            var retry = await PostAsync(host, FileWork, Key).ConfigureAwait(false);

            retry
                .GetProperty("data")
                .GetProperty("fileWork")
                .GetProperty("url")
                .GetString()
                .Should()
                .Be("https://acme.example/restock", retry.GetRawText());
            TrackerAnswers
                .RunsOf<TrackerFileWork>()
                .Should()
                .Be(before + 1, "the retry is answered by the one run the first caller started");
            signedInAfterHold
                .Should()
                .BeTrue("the run keeps its caller after the request that started it ended");
        }
        finally
        {
            release.TrySetResult();
            TrackerAnswers.Hold<TrackerFileWork>(hold: null);
        }
    }

    [Test]
    public async Task An_idempotency_key_reached_through_an_argument_that_may_be_null_refuses_the_host()
    {
        var nullableInput = TrackerContract.Sdl.Replace(
            "fileWork(input: FileWorkInput!)",
            "fileWork(input: FileWorkInput)",
            StringComparison.Ordinal
        );

        var act = () => StartAsync(c => Mapped(c.FromString(nullableInput)));

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*Mutation.fileWork's idempotency key 'input.idempotencyKey'*'input'*null*");
    }

    /// <summary>
    /// The full host, with every request resolving a <see cref="RequestScopeEnded.Watcher"/> in
    /// its scope, so <paramref name="scopeEnded"/> completes when the first request's scope is
    /// disposed.
    /// </summary>
    private static Task<WebApplication> StartWatchingScopesAsync(RequestScopeEnded scopeEnded) =>
        StartAsync(
            Full,
            more: services => services.AddScoped(_ => scopeEnded.Watch()),
            beforeGraphQL: app =>
                app.Use(
                    (context, next) =>
                    {
                        context.RequestServices.GetRequiredService<RequestScopeEnded.Watcher>();
                        return next(context);
                    }
                )
        );

    /// <summary>
    /// Sends <see cref="FileWork"/>, and goes away once its run has started; returns once the
    /// aborted request's service scope has been disposed.
    /// </summary>
    private static async Task LeaveMidRunAsync(WebApplication host, Task started, Task scopeEnded)
    {
        using (var leaving = new CancellationTokenSource())
        {
            var first = SendAsync(host, FileWork, Key, leaving.Token);
            await started
                .WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System, leaving.Token)
                .ConfigureAwait(false);
            await leaving.CancelAsync().ConfigureAwait(false);
            var gone = () => first;
            await gone.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        }
        await scopeEnded
            .WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System, CancellationToken.None)
            .ConfigureAwait(false);
    }

    private static async Task<JsonElement> SendAsync(
        WebApplication host,
        string query,
        string apiKey,
        CancellationToken ct
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = JsonContent.Create(new { query }),
        };
        request.Headers.Add("X-Api-Key", apiKey);
        using var response = await host.GetTestClient()
            .SendAsync(request, ct)
            .ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
