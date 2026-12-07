using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Client;
using Trax.Core.Extensions;
using Trax.StateMachine.Client;
using Trax.StateMachine.Tests.Helpers;

namespace Trax.StateMachine.Tests.Client;

/// <summary>
/// <c>conformance/client/defaults.json</c> and <c>conformance/limits.json</c> hold every client default and shared limit
/// once. These hold the C# clients' and engine's own to them, as the TypeScript and Rust tests hold theirs. A value that
/// differs is fixed in the library, not here.
/// </summary>
public class DefaultsParityTests
{
    // Read once for the fixture, before any test runs.
    private static JsonObject? _defaults;
    private static JsonObject? _limits;

    private static JsonObject Defaults => _defaults.NotNull();
    private static JsonObject Limits => _limits.NotNull();

    [OneTimeSetUp]
    public async Task ReadKit()
    {
        _defaults = await Read("client", "defaults.json").ConfigureAwait(false);
        _limits = await Read("limits.json").ConfigureAwait(false);
    }

    private static async Task<JsonObject> Read(params string[] parts) =>
        (JsonObject)
            JsonNode
                .Parse(
                    await File.ReadAllTextAsync(
                            Path.Combine([FixturePaths.ConformanceRoot, .. parts])
                        )
                        .ConfigureAwait(false)
                )
                .NotNull();

    private static TimeSpan Ms(JsonNode? node) =>
        TimeSpan.FromMilliseconds(node.NotNull().GetValue<double>());

    private static TimeSpan[] MsList(string key) =>
        Defaults[key].NotNull().AsArray().Select(Ms).ToArray();

    private static long Bytes(JsonNode? node) => node.NotNull().GetValue<long>();

    // Built without any of the options, so each default is the one in force.
    private static GraphQLMachineServerOptions Unset() =>
        new()
        {
            Http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }),
            Endpoint = new Uri("https://h/graphql"),
            Machine = new ClientManifestMachine
            {
                Id = "turnstile",
                IrHash = "0",
                Ir = new JsonObject(),
            },
            Socket = new NoSocket(),
        };

    private sealed class NoSocket : ISubscriptionSocket
    {
        public IDisposable Subscribe(JsonObject payload, ISubscriptionSink sink) =>
            throw new NotSupportedException();
    }

    [Test]
    public void The_request_timeout_is_the_kits()
    {
        GraphQLMachineServer.DefaultRequestTimeout.Should().Be(Ms(Defaults["requestTimeoutMs"]));
        Unset().RequestTimeout.Should().Be(Ms(Defaults["requestTimeoutMs"]));
    }

    [Test]
    public void The_retry_and_resubscribe_delays_are_the_kits()
    {
        ServerMachineController.DefaultRetryDelays.Should().Equal(MsList("retryDelaysMs"));
        GraphQLMachineServer.DefaultResubscribeDelays.Should().Equal(MsList("resubscribeDelaysMs"));
        TraxClient.DefaultResubscribeDelays.Should().Equal(MsList("resubscribeDelaysMs"));
    }

    [Test]
    public void The_most_resubscribe_attempts_are_the_kits()
    {
        var most = Defaults["maxResubscribeAttempts"].NotNull().GetValue<int>();
        TraxClient.DefaultMaxResubscribeAttempts.Should().Be(most);
        new TraxClientOptions().MaxResubscribeAttempts.Should().Be(most);
        GraphQLMachineServer.DefaultMaxResubscribeAttempts.Should().Be(most);
        Unset().MaxResubscribeAttempts.Should().Be(most);
    }

    // Only TraxClient.SubscribeAsync holds events for a reader; the other clients hand each to a callback.
    [Test]
    public void The_subscription_buffer_is_the_kits()
    {
        var size = Defaults["subscriptionBufferSize"].NotNull();
        TraxClient
            .DefaultSubscriptionBufferSize.Should()
            .Be(size["dotnet"].NotNull().GetValue<int>());
        new TraxClientOptions()
            .SubscriptionBufferSize.Should()
            .Be(TraxClient.DefaultSubscriptionBufferSize);
        size["ts"].Should().BeNull();
        size["rust"].Should().BeNull();
    }

    // A draw of 0 waits the whole step, and none waits less than the least fraction of it.
    [Test]
    public void A_resubscribe_wait_is_jittered_between_the_kits_bounds()
    {
        var jitter = Defaults["resubscribeJitter"].NotNull();
        var step = TimeSpan.FromSeconds(1);
        Backoff
            .Delay([step], 0, () => 0.0)
            .Should()
            .Be(step * jitter["mostFraction"].NotNull().GetValue<double>());
        Backoff
            .Delay([step], 0, () => 1.0)
            .Should()
            .Be(step * jitter["leastFraction"].NotNull().GetValue<double>());
    }

    [Test]
    public void The_response_and_socket_message_sizes_are_the_kits()
    {
        var response = Bytes(Defaults["maxResponseBytes"]);
        TraxHttpTransportOptions.DefaultMaxResponseSize.Should().Be(response);
        new TraxHttpTransportOptions
        {
            Http = new HttpClient(),
            Endpoint = new Uri("https://h/graphql"),
        }
            .MaxResponseSize.Should()
            .Be(response);
        Unset().MaxResponseSize.Should().Be(response);
        new GraphQLSubscriptionSocketOptions { Endpoint = new Uri("wss://h/graphql") }
            .MaxMessageSize.Should()
            .Be((int)Bytes(Defaults["maxSocketMessageBytes"].NotNull()["dotnet"]));
    }

    [Test]
    public void The_sockets_timing_is_the_kits()
    {
        var timing = Defaults["socket"].NotNull()["dotnet"].NotNull();
        var socket = new GraphQLSubscriptionSocketOptions { Endpoint = new Uri("wss://h/graphql") };
        socket.ConnectTimeout.Should().Be(Ms(timing["connectTimeoutMs"]));
        socket.KeepAliveInterval.Should().Be(Ms(timing["keepAliveIntervalMs"]));
        socket.KeepAliveTimeout.Should().Be(Ms(timing["keepAliveTimeoutMs"]));
    }

    [Test]
    public void Only_the_kits_refused_close_codes_turn_the_caller_away()
    {
        var codes = Defaults["closeCodes"].NotNull();
        foreach (var refused in codes["refused"].NotNull().AsObject())
            new SocketClosedException(
                "closed",
                int.Parse(refused.Key, System.Globalization.CultureInfo.InvariantCulture)
            )
                .Refused.Should()
                .BeTrue(refused.Key);
        foreach (var transient in codes["transient"].NotNull().AsArray())
            new SocketClosedException("closed", transient.NotNull().GetValue<int>())
                .Refused.Should()
                .BeFalse(transient.ToString());
    }

    [Test]
    public void The_shared_limits_are_the_kits()
    {
        EventPlanner.MaxNesting.Should().Be(Limits["maxValueDepth"].NotNull().GetValue<int>());
        EventPlanner
            .MaxExpansions.Should()
            .Be(Limits["maxPlanExpansions"].NotNull().GetValue<int>());
        TraxHttpTransport.MaxTimeout.Should().Be(Ms(Limits["maxTimerMs"]));
    }
}
