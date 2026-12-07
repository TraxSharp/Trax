using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Subscriptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Trax.Api.Auth.ApiKey;
using Trax.Api.DTOs;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Api.Tests.Auth;
using Trax.Api.Tests.Contracts;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Effect.Services.ChangeSignal;
using Trax.Effect.Services.EffectRegistry;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;
using Trax.Scheduler.Services.Operations;
using OperationResult = HotChocolate.Execution.OperationResult;

namespace Trax.Api.Tests;

/// <summary>
/// A subscription's authorization is decided when it subscribes and again at every connection
/// re-check interval while it runs. A lifecycle, junction, data-change or operator subscription
/// whose subscriber no longer passes ends with a <c>TRAX_AUTHORIZATION</c> error; one that still
/// passes goes on.
///
/// <para>Enforces <c>docs/adr/0011-subscriptions-carry-the-authorization-of-the-data-they-stream.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0011-subscriptions-carry-the-authorization-of-the-data-they-stream.md")]
[TestFixture]
public class SubscriptionRecheckTests
{
    private const string Adr =
        "docs/adr/0011-subscriptions-carry-the-authorization-of-the-data-they-stream.md";

    private const string OpsPolicy = "Ops";
    private const string MembersPolicy = "Members";
    private const string ActivePolicy = "ActiveAccount";
    private const string AuthorizationCode = "TRAX_AUTHORIZATION";

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private const string LifecycleQuery = "subscription { onTrainCompleted { trainName } }";
    private const string JunctionQuery =
        "subscription { onJunctionEvent(metadataId: 42) { sequence } }";
    private const string DataChangedQuery = "subscription { onDataChanged { domain } }";
    private const string OperatorQuery =
        "subscription { onMachineInstanceChanged { rowId state } }";

    public interface IMembersTrain;

    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private ManualTimeProvider _time = new(Start);
    private ServiceProvider? _provider;
    private volatile bool _opsOpen = true;
    private volatile bool _membersOpen = true;
    private volatile bool _opsThrows;
    private readonly Accounts _accounts = new();

    [SetUp]
    public void Admit()
    {
        _time = new ManualTimeProvider(Start);
        _opsOpen = true;
        _membersOpen = true;
        _opsThrows = false;
        _accounts.Suspended = false;
        _accounts.HandlersMade = 0;
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
        _provider = null;
    }

    #region Lifecycle

    [Test]
    public async Task Lifecycle_operations_view_ends_when_the_gate_no_longer_passes()
    {
        var executor = await BuildAsync(OperationsByPolicy);
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(results, () => PublishCompletedAsync("Some.Train"));

        _opsOpen = false;

        (await EndAsync(results))
            .Should()
            .Be(
                AuthorizationCode,
                "the operations gate is asked again at the re-check, per " + Adr
            );
    }

    [Test]
    public async Task Lifecycle_operations_view_goes_on_while_the_gate_passes()
    {
        var executor = await BuildAsync(OperationsByPolicy);
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(results, () => PublishCompletedAsync("Some.Train"));

        for (var i = 0; i < 3; i++)
            _time.Advance(Interval);

        var before = results.Received;
        await FirstAsync(results, () => PublishCompletedAsync("Some.Later.Train"), after: before);
        results.Ended.Should().BeFalse("a subscriber that still passes keeps receiving");
    }

    [Test]
    public async Task Lifecycle_ends_when_the_check_throws()
    {
        var executor = await BuildAsync(OperationsByPolicy);
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(results, () => PublishCompletedAsync("Some.Train"));

        _opsThrows = true;

        (await EndAsync(results))
            .Should()
            .Be(AuthorizationCode, "a check that cannot answer does not admit, per " + Adr);
    }

    [Test]
    public async Task Lifecycle_broadcast_view_ends_when_a_train_it_was_admitted_to_is_withdrawn()
    {
        var executor = await BuildAsync(g => g, MembersBroadcast());
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(
            results,
            () => PublishCompletedAsync(typeof(IMembersTrain).FullName.NotNull())
        );

        _membersOpen = false;

        (await EndAsync(results))
            .Should()
            .Be(
                AuthorizationCode,
                "a broadcast train's posture is asked again at the re-check, per " + Adr
            );
    }

    #endregion

    #region Junction events

    [Test]
    public async Task Junction_events_end_when_the_gate_no_longer_passes()
    {
        var executor = await BuildAsync(OperationsByPolicy);
        var results = Collect(await SubscribeAsync(executor, JunctionQuery));

        _opsOpen = false;

        (await EndAsync(results)).Should().Be(AuthorizationCode, "per " + Adr);
    }

    [Test]
    public async Task Junction_events_in_the_broadcast_view_end_when_the_train_is_withdrawn()
    {
        var executor = await BuildAsync(g => g, MembersBroadcast());
        var results = Collect(await SubscribeAsync(executor, JunctionQuery));

        _membersOpen = false;

        (await EndAsync(results)).Should().Be(AuthorizationCode, "per " + Adr);
    }

    #endregion

    #region Data changes

    [Test]
    public async Task Data_changes_end_when_the_gate_no_longer_passes()
    {
        var executor = await BuildAsync(OperationsByPolicy);
        var stream = await SubscribeAsync(executor, DataChangedQuery);
        var results = Collect(stream);
        await FirstAsync(
            results,
            () =>
                SendToTopicAsync(
                    nameof(LifecycleSubscriptions.OnDataChanged),
                    new DataChangedEvent(
                        ChangeDomain.WorkQueue,
                        TimeProvider.System.GetUtcNow().UtcDateTime
                    )
                )
        );

        _opsOpen = false;

        (await EndAsync(results)).Should().Be(AuthorizationCode, "per " + Adr);
    }

    #endregion

    #region Operator machine feed

    [Test]
    public async Task Operator_machine_feed_ends_when_the_gate_no_longer_passes()
    {
        var feed = Channel.CreateUnbounded<MachineInstanceRecord>();
        var executor = await BuildAsync(OperationsByPolicy, operations: Operations(feed));
        var results = Collect(await SubscribeAsync(executor, OperatorQuery));
        await FirstAsync(
            results,
            () =>
            {
                feed.Writer.TryWrite(Record());
                return Task.CompletedTask;
            }
        );

        _opsOpen = false;

        (await EndAsync(results))
            .Should()
            .Be(AuthorizationCode, "the operator feed's gate is asked again, per " + Adr);
    }

    [Test]
    public async Task Operator_machine_feed_goes_on_while_the_gate_passes()
    {
        var feed = Channel.CreateUnbounded<MachineInstanceRecord>();
        var executor = await BuildAsync(OperationsByPolicy, operations: Operations(feed));
        var results = Collect(await SubscribeAsync(executor, OperatorQuery));
        await FirstAsync(
            results,
            () =>
            {
                feed.Writer.TryWrite(Record());
                return Task.CompletedTask;
            }
        );

        for (var i = 0; i < 3; i++)
            _time.Advance(Interval);

        var before = results.Received;
        await FirstAsync(
            results,
            () =>
            {
                feed.Writer.TryWrite(Record());
                return Task.CompletedTask;
            },
            after: before
        );
        results.Ended.Should().BeFalse();
    }

    #endregion

    #region The endpoint policy

    [Test]
    public async Task An_unmarked_broadcast_train_ends_when_the_endpoint_policy_no_longer_passes()
    {
        _opsOpen = false;
        var executor = await BuildGatedAsync(UnmarkedBroadcast());
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(
            results,
            () => PublishCompletedAsync(typeof(IUnmarkedTrain).FullName.NotNull())
        );

        _accounts.Suspended = true;

        (await EndAsync(results))
            .Should()
            .Be(
                AuthorizationCode,
                "the endpoint policy is the gate of a train with no marker, and is asked again "
                    + "at the re-check, per "
                    + Adr
            );
    }

    [Test]
    public async Task An_unmarked_broadcast_train_goes_on_while_the_endpoint_policy_passes()
    {
        _opsOpen = false;
        var executor = await BuildGatedAsync(UnmarkedBroadcast());
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(
            results,
            () => PublishCompletedAsync(typeof(IUnmarkedTrain).FullName.NotNull())
        );

        for (var i = 0; i < 3; i++)
            _time.Advance(Interval);

        var before = results.Received;
        await FirstAsync(
            results,
            () => PublishCompletedAsync(typeof(IUnmarkedTrain).FullName.NotNull()),
            after: before
        );
        results.Ended.Should().BeFalse("a subscriber the endpoint policy still admits goes on");
    }

    [Test]
    public async Task The_operations_view_ends_when_the_endpoint_policy_no_longer_passes()
    {
        var executor = await BuildGatedAsync();
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(results, () => PublishCompletedAsync("Some.Train"));

        _accounts.Suspended = true;

        (await EndAsync(results))
            .Should()
            .Be(
                AuthorizationCode,
                "the endpoint policy is asked again beside the operations gate, per " + Adr
            );
    }

    [Test]
    public async Task The_operator_machine_feed_ends_when_the_endpoint_policy_no_longer_passes()
    {
        var feed = Channel.CreateUnbounded<MachineInstanceRecord>();
        var executor = await BuildGatedAsync(operations: Operations(feed));
        var results = Collect(await SubscribeAsync(executor, OperatorQuery));
        await FirstAsync(
            results,
            () =>
            {
                feed.Writer.TryWrite(Record());
                return Task.CompletedTask;
            }
        );

        _accounts.Suspended = true;

        (await EndAsync(results)).Should().Be(AuthorizationCode, "per " + Adr);
    }

    #endregion

    #region A scoped authorization handler

    [Test]
    public async Task A_train_subscription_asks_a_scoped_handler_from_a_fresh_scope_at_each_check()
    {
        var executor = await BuildAsync(g => g, ActiveMembersBroadcast(), validateScopes: true);
        var stream = await SubscribeAsync(executor, LifecycleQuery);
        var results = Collect(stream);
        await FirstAsync(
            results,
            () => PublishCompletedAsync(typeof(IMembersTrain).FullName.NotNull())
        );
        var made = _accounts.HandlersMade;
        made.Should().BeGreaterThan(0, "the train's policy ran when it subscribed");

        _time.Advance(Interval);
        var before = results.Received;
        await FirstAsync(
            results,
            () => PublishCompletedAsync(typeof(IMembersTrain).FullName.NotNull()),
            after: before
        );
        _accounts
            .HandlersMade.Should()
            .BeGreaterThan(made, "each check resolves the handler in a scope of its own");

        _accounts.Suspended = true;

        (await EndAsync(results))
            .Should()
            .Be(AuthorizationCode, "the handler reads the store again at the re-check");
    }

    [Test]
    public async Task A_socket_handshake_asks_a_scoped_handler_from_a_scope_of_its_own()
    {
        using var host = await StartSocketHostAsync(MembersBroadcast(), endpointGated: true);
        var client = host.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        using var socket = await client.ConnectClosingAsync(new Uri("ws://localhost/trax/graphql"));
        await SendAsync(
            socket,
            new { type = "connection_init", payload = new { apiKey = SocketKey } }
        );

        (await ReceiveAsync(socket))
            .GetProperty("type")
            .GetString()
            .Should()
            .Be("connection_ack", "the endpoint policy's scoped handler is resolved in a scope");
        _accounts.HandlersMade.Should().BeGreaterThan(0);
    }

    #endregion

    #region Over a socket

    [Test]
    public async Task Over_a_socket_the_subscription_ends_with_its_error_and_the_socket_stays_open()
    {
        using var host = await StartSocketHostAsync(MembersBroadcast());
        var client = host.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        using var socket = await client.ConnectClosingAsync(new Uri("ws://localhost/trax/graphql"));
        await SendAsync(
            socket,
            new { type = "connection_init", payload = new { apiKey = SocketKey } }
        );
        (await ReceiveAsync(socket)).GetProperty("type").GetString().Should().Be("connection_ack");
        await SendAsync(
            socket,
            new
            {
                id = "1",
                type = "subscribe",
                payload = new { query = LifecycleQuery },
            }
        );
        // Admitted first: the subscribe-time check sends the same error frame, so the gate closes
        // only once an event has arrived and the error can come from nowhere but the re-check.
        (await FirstFrameAsync(host, socket))
            .GetProperty("type")
            .GetString()
            .Should()
            .Be("next");

        _membersOpen = false;

        var frames = await ReceiveUntilCompleteAsync(socket);
        var raw = string.Join('\n', frames.Select(f => f.GetRawText()));
        frames.Should().HaveCountGreaterThanOrEqualTo(2, raw);
        var last = frames[^2];
        last.GetProperty("type").GetString().Should().Be("next", raw);
        var payload = last.GetProperty("payload");
        (!payload.TryGetProperty("data", out var data) || data.ValueKind == JsonValueKind.Null)
            .Should()
            .BeTrue("the last result carries no event: " + raw);
        payload
            .GetProperty("errors")
            .EnumerateArray()
            .Single()
            .GetProperty("extensions")
            .GetProperty("code")
            .GetString()
            .Should()
            .Be(AuthorizationCode, "per " + Adr);

        await SendAsync(socket, new { type = "ping" });
        (await ReceiveAsync(socket))
            .GetProperty("type")
            .GetString()
            .Should()
            .Be("pong", "the socket stays open");
    }

    private static async Task<List<JsonElement>> ReceiveUntilCompleteAsync(WebSocket socket)
    {
        // Events published before the first frame arrived may still be on their way, and the
        // server may send a keep-alive. The re-check's error is the stream's last result, a
        // `next` frame carrying only errors, and the operation then completes.
        var frames = new List<JsonElement>();
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(15);
        while (
            frames.Count == 0
            || !string.Equals(
                frames[^1].GetProperty("type").GetString(),
                "complete",
                StringComparison.Ordinal
            )
        )
        {
            TimeProvider
                .System.GetUtcNow()
                .UtcDateTime.Should()
                .BeBefore(deadline, "the re-check ends the subscription within a few intervals");
            var frame = await ReceiveAsync(socket).ConfigureAwait(false);
            if (frame.GetProperty("type").GetString() is not ("ping" or "pong"))
                frames.Add(frame);
        }
        return frames;
    }

    private const string SocketKey = "recheck-socket-key-0123456789abcdefghijk";

    /// <summary>
    /// Publishes a completed run of the broadcast train until the socket's first frame arrives,
    /// and returns it. The subscribe frame can reach the server before its topic is registered.
    /// </summary>
    private static async Task<JsonElement> FirstFrameAsync(IHost host, WebSocket socket)
    {
        var sender = host.Services.GetRequiredService<ITopicEventSender>();
        var first = ReceiveAsync(socket);
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10);
        while (!first.IsCompleted && TimeProvider.System.GetUtcNow().UtcDateTime < deadline)
        {
            await sender
                .SendAsync(
                    nameof(LifecycleSubscriptions.OnTrainCompleted),
                    Completed(typeof(IMembersTrain).FullName.NotNull())
                )
                .ConfigureAwait(false);
            // allowed-delay: re-publish interval, bounded by the 10s deadline; WhenAny wakes the
            // instant the frame arrives.
            await Task.WhenAny(first, Task.Delay(100)).ConfigureAwait(false);
        }
        return await first.ConfigureAwait(false);
    }

    private async Task<IHost> StartSocketHostAsync(
        TrainRegistration broadcast,
        bool endpointGated = false
    )
    {
        var discovery = Substitute.For<ITrainDiscoveryService>();
        discovery.DiscoverTrains().Returns([broadcast]);
        var host = new HostBuilder()
            .UseDefaultServiceProvider(o => o.ValidateScopes = endpointGated)
            .ConfigureWebHost(web =>
                web.UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddLogging();
                        services.AddRouting();
                        services.AddSingleton<TraxMarker>();
                        services.AddSingleton(discovery);
                        services.AddSingleton(Substitute.For<IEffectRegistry>());
                        services.AddTraxApiKeyAuth(keys => keys.Add(SocketKey, id: "member"));
                        services.AddAuthorization(o =>
                        {
                            o.AddPolicy(MembersPolicy, p => p.RequireAssertion(_ => _membersOpen));
                            o.AddPolicy(ActivePolicy, p => p.AddRequirements(new ActiveAccount()));
                            o.AddPolicy(OpsPolicy, p => p.RequireAssertion(_ => _opsOpen));
                        });
                        services.AddSingleton(_accounts);
                        services.AddScoped<IAuthorizationHandler, ActiveAccountHandler>();
                        if (endpointGated)
                        {
                            services.AddScoped(_ => Substitute.For<IOperationsService>());
                            services.AddScoped(_ => Substitute.For<ITrainExecutionService>());
                        }
                        services.AddDbContext<OrderTestDbContext>(o =>
                            o.UseInMemoryDatabase("SubscriptionRecheckSocket_" + Guid.NewGuid())
                        );
                        Trax.Api.GraphQL.Extensions.GraphQLServiceExtensions.AddTraxGraphQL(
                            services,
                            g =>
                                (
                                    endpointGated
                                        ? EndpointGated(g)
                                        : g.AddDbContext<OrderTestDbContext>()
                                ).RecheckConnectionCredentialsEvery(TimeSpan.FromSeconds(1))
                        );
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseAuthentication();
                        app.UseAuthorization();
                        app.UseEndpoints(e => e.MapGraphQL("/trax/graphql", "trax"));
                    })
            )
            .Build();
        await host.StartAsync().ConfigureAwait(false);
        return host;
    }

    private static async Task SendAsync(WebSocket socket, object message)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket
            .SendAsync(
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message)),
                WebSocketMessageType.Text,
                endOfMessage: true,
                cts.Token
            )
            .ConfigureAwait(false);
    }

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket)
    {
        var buffer = new byte[8192];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var text = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, cts.Token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException(
                    $"The socket closed: {result.CloseStatus} {result.CloseStatusDescription}"
                );
            await text.WriteAsync(buffer, 0, result.Count, CancellationToken.None)
                .ConfigureAwait(false);
            if (result.EndOfMessage)
                break;
        }
        return JsonDocument.Parse(text.ToArray()).RootElement.Clone();
    }

    #endregion


    #region A contract schema

    [Test]
    public async Task A_contract_subscriber_who_loses_the_role_its_field_needs_has_the_stream_ended()
    {
        TrackerAnswers.Set<TrackerSessionTopic, string>(t => "tracker.session." + t.Id);
        TrackerAnswers.Set<TrackerSessionRead, TrackerSession>(r => new TrackerSession(
            r.Id,
            "Restock"
        ));
        await using var app = await StartContractHostAsync();
        var client = app.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        using var socket = await client.ConnectClosingAsync(
            new Uri("ws://localhost/tracker/graphql"),
            CancellationToken.None
        );
        await SendAsync(
            socket,
            new { type = "connection_init", payload = new { apiKey = SocketKey } }
        );
        (await ReceiveAsync(socket)).GetProperty("type").GetString().Should().Be("connection_ack");
        await SendAsync(
            socket,
            new
            {
                id = "1",
                type = "subscribe",
                payload = new
                {
                    query = """subscription { sessionChanged(id: "s1") { id title } }""",
                },
            }
        );

        var first = await FirstContractFrameAsync(app, socket, "tracker.session.s1");
        first
            .GetRawText()
            .Should()
            .Contain("\"title\":\"Restock\"", "an event is answered by the answering train");

        _membersOpen = false;

        var frames = await ReceiveUntilCompleteAsync(socket);
        var raw = string.Join('\n', frames.Select(f => f.GetRawText()));
        frames[^2]
            .GetProperty("payload")
            .GetProperty("errors")
            .EnumerateArray()
            .Single()
            .GetProperty("extensions")
            .GetProperty("code")
            .GetString()
            .Should()
            .Be(
                AuthorizationCode,
                "the topic train refuses the subscriber at the re-check: " + raw
            );
    }

    [Test]
    public async Task After_a_contract_event_and_its_recheck_the_socket_still_runs_as_its_caller()
    {
        // The topic train runs once at the subscribe and once at each re-check.
        var topicRuns = 0;
        TrackerAnswers.Set<TrackerSessionTopic, string>(t =>
        {
            Interlocked.Increment(ref topicRuns);
            return "tracker.session." + t.Id;
        });
        TrackerAnswers.Set<TrackerSessionRead, TrackerSession>(r => new TrackerSession(
            r.Id,
            "Restock"
        ));
        await using var app = await StartContractHostAsync(manualClock: true).ConfigureAwait(false);
        var client = app.GetTestServer().CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        using var socket = await client
            .ConnectClosingAsync(new Uri("ws://localhost/tracker/graphql"), CancellationToken.None)
            .ConfigureAwait(false);
        await SendAsync(
                socket,
                new { type = "connection_init", payload = new { apiKey = SocketKey } }
            )
            .ConfigureAwait(false);
        (await ReceiveAsync(socket).ConfigureAwait(false))
            .GetProperty("type")
            .GetString()
            .Should()
            .Be("connection_ack");
        await SubscribeSessionAsync(socket, "1", "s1").ConfigureAwait(false);
        (await FirstContractFrameAsync(app, socket, "tracker.session.s1").ConfigureAwait(false))
            .GetProperty("type")
            .GetString()
            .Should()
            .Be("next");
        await RecheckAsync(() => Volatile.Read(ref topicRuns)).ConfigureAwait(false);

        // A second subscribe on the same socket runs the topic train, which needs the admin
        // policy, as the socket's caller.
        await SubscribeSessionAsync(socket, "2", "s2").ConfigureAwait(false);
        var second = await FrameForAsync(app, socket, "2", "tracker.session.s2")
            .ConfigureAwait(false);

        second
            .GetRawText()
            .Should()
            .Contain(
                "\"id\":\"s2\"",
                "the socket's later operations still run as its caller, after an event and a re-check ran"
            );
    }

    /// <summary>
    /// Moves the clock an interval at a time until <paramref name="topicRuns"/> goes up, so the
    /// first subscription's re-check is known to have run.
    /// </summary>
    private async Task RecheckAsync(Func<int> topicRuns)
    {
        var before = topicRuns();
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10);
        while (topicRuns() == before && TimeProvider.System.GetUtcNow().UtcDateTime < deadline)
        {
            _time.Advance(Interval);
            // allowed-delay: lets the re-check run, bounded by the 10s deadline.
            await Task.Delay(
                    TimeSpan.FromMilliseconds(50),
                    TimeProvider.System,
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }
        topicRuns().Should().BeGreaterThan(before, "the re-check runs the topic train again");
    }

    private static Task SubscribeSessionAsync(WebSocket socket, string id, string session) =>
        SendAsync(
            socket,
            new
            {
                id,
                type = "subscribe",
                payload = new
                {
                    query = "subscription { sessionChanged(id: \"" + session + "\") { id title } }",
                },
            }
        );

    /// <summary>
    /// Sends to <paramref name="topic"/> until a frame for operation <paramref name="id"/> arrives,
    /// skipping the other operations' frames and keep-alives, and returns it.
    /// </summary>
    private static async Task<JsonElement> FrameForAsync(
        WebApplication app,
        WebSocket socket,
        string id,
        string topic
    )
    {
        var sender = app.Services.GetRequiredService<ITopicEventSender>();
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10);
        var next = ReceiveAsync(socket);
        while (TimeProvider.System.GetUtcNow().UtcDateTime < deadline)
        {
            await sender
                .SendAsync(
                    topic,
                    new Trax.Api.GraphQL.Contracts.ContractTopicEvent(),
                    CancellationToken.None
                )
                .ConfigureAwait(false);
            // allowed-delay: re-publish interval, bounded by the 10s deadline; WhenAny wakes the
            // instant a frame arrives.
            await Task.WhenAny(next, Task.Delay(100, CancellationToken.None)).ConfigureAwait(false);
            while (next.IsCompleted)
            {
                var frame = await next.ConfigureAwait(false);
                if (
                    frame.TryGetProperty("id", out var frameId)
                    && string.Equals(frameId.GetString(), id, StringComparison.Ordinal)
                )
                    return frame;
                next = ReceiveAsync(socket);
            }
        }
        throw new TimeoutException($"No frame for operation {id} within ten seconds.");
    }

    /// <summary>Sends to the topic until the socket's first frame arrives, and returns it.</summary>
    private static async Task<JsonElement> FirstContractFrameAsync(
        WebApplication app,
        WebSocket socket,
        string topic
    )
    {
        var sender = app.Services.GetRequiredService<ITopicEventSender>();
        var first = ReceiveAsync(socket);
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10);
        while (!first.IsCompleted && TimeProvider.System.GetUtcNow().UtcDateTime < deadline)
        {
            await sender
                .SendAsync(
                    topic,
                    new Trax.Api.GraphQL.Contracts.ContractTopicEvent(),
                    CancellationToken.None
                )
                .ConfigureAwait(false);
            // allowed-delay: re-publish interval, bounded by the 10s deadline; WhenAny wakes the
            // instant the frame arrives.
            await Task.WhenAny(first, Task.Delay(100, CancellationToken.None))
                .ConfigureAwait(false);
        }
        return await first.ConfigureAwait(false);
    }

    /// <summary>
    /// A host serving the Tracker session contract. With <paramref name="manualClock"/> its clock
    /// is the test's, re-checking every <see cref="Interval"/> as the test advances it; otherwise
    /// it re-checks every second of real time.
    /// </summary>
    private async Task<WebApplication> StartContractHostAsync(bool manualClock = false)
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development }
        );
        builder.WebHost.UseTestServer();
        var services = builder.Services;
        services.AddLogging();
        services.AddRouting();
        services.AddTraxApiKeyAuth(keys => keys.Add(SocketKey, id: "member"));
        services.AddAuthorization(o =>
            o.AddPolicy("AdminPolicy", p => p.RequireAssertion(_ => _membersOpen))
        );
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UseInMemory().AddJson())
                .AddMediator(mediator =>
                    mediator
                        .ScanAssemblies(typeof(SubscriptionRecheckTests).Assembly)
                        .AllowMissingAuthorizationService()
                )
        );
        services.AddTraxApi();
        if (manualClock)
            services.AddSingleton<TimeProvider>(_time);
        Trax.Api.GraphQL.Extensions.GraphQLServiceExtensions.AddTraxGraphQL(
            services,
            g =>
                g.RecheckConnectionCredentialsEvery(
                        manualClock ? Interval : TimeSpan.FromSeconds(1)
                    )
                    .AddContractSchema(
                        "tracker",
                        c =>
                            c.FromString(TrackerSessionContract.Sdl)
                                .At("/tracker/graphql")
                                .Field("Query.server", f => f.Train<ITrackerServerTrain>())
                                .Field(
                                    "Subscription.sessionChanged",
                                    f =>
                                        f.Topic<ITrackerSessionTopicTrain>()
                                            .AnswerWith<ITrackerSessionTrain>()
                                )
                    )
        );

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        Trax.Api.GraphQL.Extensions.GraphQLServiceExtensions.UseTraxGraphQL(app);
        await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
        return app;
    }

    #endregion

    #region Host

    private static TraxGraphQLBuilder OperationsByPolicy(TraxGraphQLBuilder g) =>
        g.ExposeOperationQueries().GateOperations(policy: OpsPolicy);

    // The operations queries give the schema a query root; the order fixture's models are public,
    // which a gated endpoint refuses.
    private static TraxGraphQLBuilder EndpointGated(TraxGraphQLBuilder g) =>
        OperationsByPolicy(g).RequireAuthorization(ActivePolicy);

    private Task<IRequestExecutor> BuildGatedAsync(
        TrainRegistration? broadcast = null,
        IOperationsService? operations = null
    ) => BuildAsync(EndpointGated, broadcast, operations, queryModels: false);

    /// <summary>Whether the caller's account is suspended: state the endpoint policy reads, outside the principal.</summary>
    private sealed class Accounts
    {
        private volatile bool _suspended;
        private int _handlersMade;

        /// <summary>How many handlers were built, one per scope that resolved it.</summary>
        public int HandlersMade
        {
            get => Volatile.Read(ref _handlersMade);
            set => Volatile.Write(ref _handlersMade, value);
        }

        public void HandlerMade() => Interlocked.Increment(ref _handlersMade);

        public bool Suspended
        {
            get => _suspended;
            set => _suspended = value;
        }
    }

    private sealed class ActiveAccount : IAuthorizationRequirement;

    /// <summary>Scoped, as a handler that reads a store usually is.</summary>
    private sealed class ActiveAccountHandler : AuthorizationHandler<ActiveAccount>
    {
        private readonly Accounts accounts;

        public ActiveAccountHandler(Accounts accounts)
        {
            this.accounts = accounts;
            accounts.HandlerMade();
        }

        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            ActiveAccount requirement
        )
        {
            if (!accounts.Suspended)
                context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private async Task<IRequestExecutor> BuildAsync(
        Func<TraxGraphQLBuilder, TraxGraphQLBuilder> configure,
        TrainRegistration? broadcast = null,
        IOperationsService? operations = null,
        bool queryModels = true,
        bool validateScopes = false
    )
    {
        var discovery = Substitute.For<ITrainDiscoveryService>();
        discovery.DiscoverTrains().Returns(broadcast is null ? [] : [broadcast]);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TraxMarker>();
        services.AddSingleton(discovery);
        services.AddSingleton(Substitute.For<IEffectRegistry>());
        services.AddSingleton<TimeProvider>(_time);
        if (operations is not null)
            services.AddSingleton(operations);
        services.AddAuthorizationCore(o =>
        {
            o.AddPolicy(
                OpsPolicy,
                p =>
                    p.RequireAssertion(_ =>
                        _opsThrows
                            ? throw new InvalidOperationException("The policy store is down.")
                            : _opsOpen
                    )
            );
            o.AddPolicy(MembersPolicy, p => p.RequireAssertion(_ => _membersOpen));
            o.AddPolicy(ActivePolicy, p => p.AddRequirements(new ActiveAccount()));
        });
        services.AddSingleton(_accounts);
        services.AddScoped<IAuthorizationHandler, ActiveAccountHandler>();
        services.AddDbContext<OrderTestDbContext>(o =>
            o.UseInMemoryDatabase("SubscriptionRecheck_" + Guid.NewGuid())
        );
        Trax.Api.GraphQL.Extensions.GraphQLServiceExtensions.AddTraxGraphQL(
            services,
            g =>
                configure(
                    (
                        queryModels ? g.AddDbContext<OrderTestDbContext>() : g
                    ).RecheckConnectionCredentialsEvery(Interval)
                )
        );

        _provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = validateScopes }
        );
        return await _provider
            .GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync("trax")
            .ConfigureAwait(false);
    }

    private static TrainRegistration MembersBroadcast(string policy = MembersPolicy) =>
        new()
        {
            ServiceType = typeof(IMembersTrain),
            ImplementationType = typeof(IMembersTrain),
            InputType = typeof(object),
            OutputType = typeof(object),
            Lifetime = ServiceLifetime.Transient,
            ServiceTypeName = typeof(IMembersTrain).FullName.NotNull(),
            ImplementationTypeName = typeof(IMembersTrain).FullName.NotNull(),
            InputTypeName = "Object",
            OutputTypeName = "Object",
            RequiredPolicies = [policy],
            RequiredRoles = [],
            HasAuthorizeAttribute = true,
            HasAllowAnonymousAttribute = false,
            IsQuery = false,
            IsMutation = false,
            IsBroadcastEnabled = true,
            GraphQLOperations = GraphQLOperation.Run,
            IsRemote = false,
        };

    // A broadcast train whose policy is decided by the scoped handler.
    private static TrainRegistration ActiveMembersBroadcast() => MembersBroadcast(ActivePolicy);

    public interface IUnmarkedTrain;

    // A broadcast train with no posture of its own: the endpoint policy is its gate.
    private static TrainRegistration UnmarkedBroadcast() =>
        new()
        {
            ServiceType = typeof(IUnmarkedTrain),
            ImplementationType = typeof(IUnmarkedTrain),
            InputType = typeof(object),
            OutputType = typeof(object),
            Lifetime = ServiceLifetime.Transient,
            ServiceTypeName = typeof(IUnmarkedTrain).FullName.NotNull(),
            ImplementationTypeName = typeof(IUnmarkedTrain).FullName.NotNull(),
            InputTypeName = "Object",
            OutputTypeName = "Object",
            RequiredPolicies = [],
            RequiredRoles = [],
            HasAuthorizeAttribute = false,
            HasAllowAnonymousAttribute = false,
            IsQuery = false,
            IsMutation = false,
            IsBroadcastEnabled = true,
            GraphQLOperations = GraphQLOperation.Run,
            IsRemote = false,
        };

    private static IOperationsService Operations(Channel<MachineInstanceRecord> feed)
    {
        var operations = Substitute.For<IOperationsService>();
        operations
            .WatchMachineInstancesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => Read(feed, call.ArgAt<CancellationToken>(1)));
        return operations;
    }

    private static async IAsyncEnumerable<MachineInstanceRecord> Read(
        Channel<MachineInstanceRecord> feed,
        [EnumeratorCancellation] CancellationToken ct = default
    )
    {
        await foreach (var record in feed.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            yield return record;
    }

    private static MachineInstanceRecord Record() =>
        new(
            RowId: 1,
            Machine: "wizard",
            OwnerKind: SnapshotOwnerKind.User,
            Id: Guid.NewGuid(),
            State: "Naming",
            Version: 1,
            CreatedAt: TimeProvider.System.GetUtcNow(),
            UpdatedAt: TimeProvider.System.GetUtcNow(),
            HasLiveInvokedRun: false
        );

    private Task PublishCompletedAsync(string trainName) =>
        SendToTopicAsync(nameof(LifecycleSubscriptions.OnTrainCompleted), Completed(trainName));

    private static TrainLifecycleEvent Completed(string trainName) =>
        new(
            MetadataId: 1,
            ExternalId: "ext",
            TrainName: trainName,
            TrainState: TrainState.Completed,
            Timestamp: TimeProvider.System.GetUtcNow().UtcDateTime,
            FailureJunction: null,
            FailureReason: null,
            Output: null,
            HostName: "worker-1",
            HostEnvironment: "Production"
        );

    private async Task SendToTopicAsync<T>(string topic, T message) =>
        await _provider
            .NotNull()
            .GetRequiredService<ITopicEventSender>()
            .SendAsync(topic, message)
            .AsTask()
            .ConfigureAwait(false);

    private static async Task<IResponseStream> SubscribeAsync(
        IRequestExecutor executor,
        string query
    )
    {
        var user = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "member")], "Test")
        );
        var result = await executor
            .ExecuteAsync(
                OperationRequestBuilder
                    .New()
                    .SetDocument(query)
                    .SetGlobalState("ClaimsPrincipal", user)
                    .Build()
            )
            .ConfigureAwait(false);
        return result
            .Should()
            .BeAssignableTo<IResponseStream>(
                "the subscriber passes when it subscribes: {0}",
                (result as OperationResult)?.ToJson()
            )
            .Which;
    }

    #endregion

    #region Reading

    /// <summary>Every result of a subscription, read in the background until it ends.</summary>
    private sealed class Results
    {
        private readonly List<OperationResult> _items = [];
        private readonly Lock _gate = new();

        public Task Reading { get; set; } = Task.CompletedTask;

        public bool Ended => Reading.IsCompleted;

        public int Received
        {
            get
            {
                lock (_gate)
                    return _items.Count;
            }
        }

        public IReadOnlyList<OperationResult> Items
        {
            get
            {
                lock (_gate)
                    return [.. _items];
            }
        }

        public void Add(OperationResult result)
        {
            lock (_gate)
                _items.Add(result);
        }
    }

    private static Results Collect(IResponseStream stream)
    {
        var results = new Results();
        results.Reading = Task.Run(async () =>
        {
            await using (stream.ConfigureAwait(false))
                await foreach (var result in stream.ReadResultsAsync().ConfigureAwait(false))
                    results.Add(result);
        });
        return results;
    }

    /// <summary>Publishes with <paramref name="publish"/> until a result past <paramref name="after"/> arrives.</summary>
    private static async Task FirstAsync(Results results, Func<Task> publish, int after = 0)
    {
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10);
        while (
            results.Received <= after
            && !results.Ended
            && TimeProvider.System.GetUtcNow().UtcDateTime < deadline
        )
        {
            await publish().ConfigureAwait(false);
            // allowed-delay: re-publish interval, bounded by the 10s deadline; ExecuteAsync can
            // return before the topic subscription is registered.
            await Task.WhenAny(results.Reading, Task.Delay(100)).ConfigureAwait(false);
        }
        results.Received.Should().BeGreaterThan(after, "an event should reach the subscriber");
        results.Items[after].Errors.Should().BeNullOrEmpty();
    }

    /// <summary>
    /// Moves the clock on an interval at a time until the subscription ends, and returns the code
    /// of the error it ended with.
    /// </summary>
    private async Task<string?> EndAsync(Results results)
    {
        var deadline = TimeProvider.System.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10);
        while (!results.Ended && TimeProvider.System.GetUtcNow().UtcDateTime < deadline)
        {
            _time.Advance(Interval);
            // allowed-delay: lets the re-check run, bounded by the 10s deadline; WhenAny wakes the
            // instant the subscription ends.
            await Task.WhenAny(results.Reading, Task.Delay(50)).ConfigureAwait(false);
        }

        results.Ended.Should().BeTrue("a subscriber that no longer passes is not kept");
        await results.Reading.ConfigureAwait(false);
        results.Items.Should().NotBeEmpty();
        using var last = JsonDocument.Parse(results.Items[^1].ToJson());
        (
            !last.RootElement.TryGetProperty("data", out var data)
            || data.ValueKind == JsonValueKind.Null
        )
            .Should()
            .BeTrue("the last result carries no event: " + last.RootElement.GetRawText());
        var raw = last.RootElement.GetRawText();
        last.RootElement.TryGetProperty("errors", out var errors)
            .Should()
            .BeTrue("the subscription ends with an error: " + raw);
        return
            errors.EnumerateArray().Single().TryGetProperty("extensions", out var extensions)
            && extensions.TryGetProperty("code", out var code)
            ? code.GetString()
            : raw;
    }

    #endregion
}
