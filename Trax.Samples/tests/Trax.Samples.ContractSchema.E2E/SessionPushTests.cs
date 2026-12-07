using AwesomeAssertions;
using HotChocolate.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Contracts;
using Trax.Client;
using Trax.Samples.ContractSchema.E2E.Fixtures;
using Trax.Samples.ContractSchema.Widgets.Auth;
using Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

namespace Trax.Samples.ContractSchema.E2E;

/// <summary>
/// Tracker's client follows a session over Widgets' push, and falls back to reading the session
/// when the push is refused: the two paths Tracker's file asks of every server.
/// </summary>
[TestFixture]
[NonParallelizable]
public class SessionPushTests
{
    private WidgetsFactory? _host;

    private WidgetsFactory _widgets => _host ??= new WidgetsFactory();

    [TearDown]
    public async Task Stop()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
        _host = null;
    }

    [Test]
    public async Task A_caller_who_joined_is_pushed_the_session_when_someone_else_joins()
    {
        using var kim = new TrackerCaller(_widgets, DemoKeys.KimKey);
        using var sam = new TrackerCaller(_widgets, DemoKeys.SamKey);
        await JoinAsync(kim, "kim-1");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        await using var stream = kim
            .Client.SubscribeAsync(
                TrackerDocuments.SessionChanged,
                new SessionVariables("s1"),
                timeout.Token
            )
            .GetAsyncEnumerator(timeout.Token);
        var next = stream.MoveNextAsync().AsTask();
        await JoinAsync(sam, "sam-1");
        await PumpUntilAsync(next, timeout.Token);

        (await next.ConfigureAwait(false)).Should().BeTrue();
        var pushed = stream
            .Current.Should()
            .BeOfType<TraxStreamEvent<SessionChangedData>.Next>()
            .Subject;
        pushed.Data.SessionChanged.People.Should().Equal("kim", "sam");
        pushed.Data.SessionChanged.State.Should().Be("JOINED");
    }

    [Test]
    public async Task A_caller_who_has_not_joined_is_refused_and_reads_the_session_instead()
    {
        using var sam = new TrackerCaller(_widgets, DemoKeys.SamKey);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        TraxStreamEvent<SessionChangedData>? last = null;
        await foreach (
            var e in sam
                .Client.SubscribeAsync(
                    TrackerDocuments.SessionChanged,
                    new SessionVariables("s1"),
                    timeout.Token
                )
                .ConfigureAwait(false)
        )
            last = e;

        last.Should()
            .BeOfType<TraxStreamEvent<SessionChangedData>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Refused, "the topic train refuses a caller who has not joined");

        var read = await sam
            .Client.SendAsync(TrackerDocuments.Session, new SessionVariables("s1"), timeout.Token)
            .ConfigureAwait(false);
        read.Data.Should().NotBeNull();
        var session = read.Data.Session;
        session.Should().NotBeNull();
        session.State.Should().Be("LISTED");
        session.Actions.Should().Equal(["JOIN"], "the machine offers Sam only the join");
    }

    private static async Task JoinAsync(TrackerCaller caller, string key)
    {
        var answer = await caller
            .Client.SendAsync(
                TrackerDocuments.Join,
                new JoinVariables(new JoinInputView(key, "s1")),
                CancellationToken.None
            )
            .ConfigureAwait(false);
        answer.Errors.Should().BeEmpty();
    }

    /// <summary>
    /// Tells the session's followers it changed until the first push arrives: the subscribe frame
    /// can reach Widgets after the join's own push was sent.
    /// </summary>
    private async Task PumpUntilAsync(Task<bool> next, CancellationToken ct)
    {
        var sender = _widgets.Services.GetRequiredService<ITopicEventSender>();
        while (!next.IsCompleted && !ct.IsCancellationRequested)
        {
            await sender
                .SendAsync(SessionBoard.TopicOf("s1"), new ContractTopicEvent("test"), ct)
                .ConfigureAwait(false);
            // allowed-delay: re-send interval, bounded by the test's timeout; WhenAny wakes the
            // instant the push arrives.
            await Task.WhenAny(next, Task.Delay(100, ct)).ConfigureAwait(false);
        }
    }
}
