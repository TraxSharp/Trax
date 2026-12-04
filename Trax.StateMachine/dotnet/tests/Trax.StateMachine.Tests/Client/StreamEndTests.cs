using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Trax.Client;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Tests.Client;

/// <summary>
/// How a stream followed over a real graphql-transport-ws socket ends, as a caller who falls back to reading sees it
/// through <see cref="TraxClient.SubscribeAsync{TVariables, TResult}"/>: a connection the host refuses ends it as
/// <see cref="TraxStreamEndReason.Refused"/> with no second connection, and a socket that drops and cannot be
/// reconnected ends it as <see cref="TraxStreamEndReason.Lost"/> after the last try.
/// </summary>
public class StreamEndTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static readonly TraxDocument<TraxNoVariables, ChangedResult> Changed = new(
        "Changed",
        TraxOperationKind.Subscription,
        "trax_console_Changed_abc",
        "subscription Changed { onDataChanged { domain } }"
    );

    public sealed record ChangedResult
    {
        [JsonPropertyName("onDataChanged")]
        public required ChangedDomain OnDataChanged { get; init; }
    }

    public sealed record ChangedDomain
    {
        [JsonPropertyName("domain")]
        public required string Domain { get; init; }
    }

    private static JsonObject Frame(string domain) =>
        new()
        {
            ["data"] = new JsonObject
            {
                ["onDataChanged"] = new JsonObject { ["domain"] = domain },
            },
        };

    private static TraxClient Client(ISubscriptionSocket socket, int? maxResubscribeAttempts) =>
        new(
            new TraxHttpTransport(
                new TraxHttpTransportOptions
                {
                    Http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }),
                    HandlerFollowsNoRedirects = true,
                    Endpoint = new Uri("https://host/trax/graphql"),
                    Socket = socket,
                }
            ),
            new TraxClientOptions
            {
                ResubscribeDelays = [TimeSpan.FromMilliseconds(10)],
                MaxResubscribeAttempts = maxResubscribeAttempts,
            }
        );

    // Every event of the stream until it ends, as a consumer's await foreach reads them.
    private static async Task<List<TraxStreamEvent<ChangedResult>>> Read(TraxClient client)
    {
        using var timeout = new CancellationTokenSource(Wait);
        var events = new List<TraxStreamEvent<ChangedResult>>();
        await foreach (
            var e in client
                .SubscribeAsync(Changed, TraxNoVariables.Instance, timeout.Token)
                .ConfigureAwait(false)
        )
            events.Add(e);
        return events;
    }

    [Test]
    public async Task A_connection_init_the_host_refuses_ends_the_stream_as_refused_with_no_reconnect()
    {
        var host = new WireHost(peer => peer.RefuseInitAsync(4403, "Forbidden"));
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);

        var events = await Read(Client(socket, maxResubscribeAttempts: 3));

        var ended = events
            .Should()
            .ContainSingle()
            .Which.Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Subject;
        ended.Reason.Should().Be(TraxStreamEndReason.Refused);
        ended.Failure.NotNull().CloseStatus.Should().Be(4403);
        // negative-wait: a reconnect would have connected again within the 10 ms delay.
        await Task.Delay(300);
        host.Connections.Should().Be(1, "a refusal is not retried");
    }

    [Test]
    public async Task A_socket_that_drops_is_reconnected_and_after_the_last_try_the_stream_ends_as_lost()
    {
        var host = new WireHost(
            async peer =>
            {
                await peer.AckAsync().ConfigureAwait(false);
                await peer.NextAsync(await peer.SubscribedAsync().ConfigureAwait(false), Frame("A"))
                    .ConfigureAwait(false);
                peer.Drop();
            },
            // Every reconnect after the drop is upgraded, and dropped before it is acknowledged.
            async peer =>
            {
                await peer.UpgradeAsync().ConfigureAwait(false);
                peer.Drop();
            }
        );
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);

        var events = await Read(Client(socket, maxResubscribeAttempts: 2));

        events.Select(e => e.GetType().Name).Should().Equal("Next", "Interrupted", "Ended");
        events[^1]
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Lost);
        host.Connections.Should().Be(3, "the first connection, then the two tries");
    }

    [Test]
    public async Task A_stream_the_host_completes_ends_as_completed()
    {
        var host = new WireHost(async peer =>
        {
            await peer.AckAsync().ConfigureAwait(false);
            var id = await peer.SubscribedAsync().ConfigureAwait(false);
            await peer.NextAsync(id, Frame("A")).ConfigureAwait(false);
            await peer.SendAsync($$"""{"id":"{{id}}","type":"complete"}""").ConfigureAwait(false);
            await peer.GoneAsync().ConfigureAwait(false);
        });
        await using var hostDisposal = host.ConfigureAwait(false);
        var socket = new GraphQLSubscriptionSocket(
            new GraphQLSubscriptionSocketOptions { Endpoint = host.Endpoint }
        );
        await using var socketDisposal = socket.ConfigureAwait(false);

        var events = await Read(Client(socket, maxResubscribeAttempts: null));

        events.Select(e => e.GetType().Name).Should().Equal("Next", "Ended");
        events[^1]
            .Should()
            .BeOfType<TraxStreamEvent<ChangedResult>.Ended>()
            .Which.Reason.Should()
            .Be(TraxStreamEndReason.Completed);
    }
}
