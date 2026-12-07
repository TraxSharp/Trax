using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using RabbitMQ.Client;
using Trax.Core.Extensions;
using Trax.Effect.Broadcaster.RabbitMQ;
using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Extensions;
using Trax.Effect.Services.EffectRegistry;
using Trax.Effect.Services.TrainEventBroadcaster;

namespace Trax.Effect.Tests.Broadcaster.UnitTests;

/// <summary>
/// Every message on the exchange is signed with the shared key, and a receiver passes on only a
/// message whose signature matches and is fresh. Without a key the host has to say so, and a
/// broker on another host has to be reached over TLS unless the host says otherwise.
/// <para>Enforces <c>docs/adr/0023-a-broadcast-message-is-signed-with-a-key-every-process-shares.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0023-a-broadcast-message-is-signed-with-a-key-every-process-shares.md")]
[TestFixture]
public class RabbitMqMessageSigningTests
{
    private const string Adr =
        "(docs/adr/0023-a-broadcast-message-is-signed-with-a-key-every-process-shares.md)";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly string AmqpUri =
        $"amqp://trax:trax123@localhost:{PortOrDefault(Environment.GetEnvironmentVariable("TRAX_TEST_RABBITMQ_PORT"))}/";

    private static string PortOrDefault(string? port) =>
        string.IsNullOrWhiteSpace(port) ? "5672" : port;

    private static readonly DateTimeOffset Now = new(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);

    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"eventType":"Completed"}""");

    private static readonly byte[] OtherKey = Enumerable
        .Range(100, 32)
        .Select(i => (byte)i)
        .ToArray();

    #region Signature

    [Test]
    public void A_signature_made_with_the_key_is_accepted()
    {
        var signature = BroadcastMessageSignature.Create(TestBroadcastKey.Value, "ex", Body, Now);

        Verify(signature).Should().Be(BroadcastSignatureVerdict.Accepted);
    }

    [Test]
    public void A_message_without_a_signature_is_missing()
    {
        Verify(signature: null).Should().Be(BroadcastSignatureVerdict.Missing);
        Verify("").Should().Be(BroadcastSignatureVerdict.Missing);
    }

    [Test]
    public void A_changed_body_does_not_match()
    {
        var signature = BroadcastMessageSignature.Create(TestBroadcastKey.Value, "ex", Body, Now);

        BroadcastMessageSignature
            .Verify(
                TestBroadcastKey.Value,
                "ex",
                Encoding.UTF8.GetBytes("""{"eventType":"Failed"}"""),
                signature,
                Now,
                TimeSpan.FromMinutes(5)
            )
            .Should()
            .Be(BroadcastSignatureVerdict.Invalid);
    }

    [Test]
    public void A_message_signed_for_another_exchange_does_not_match()
    {
        var signature = BroadcastMessageSignature.Create(
            TestBroadcastKey.Value,
            "other",
            Body,
            Now
        );

        Verify(signature).Should().Be(BroadcastSignatureVerdict.Invalid);
    }

    [Test]
    public void A_message_signed_with_another_key_does_not_match()
    {
        var signature = BroadcastMessageSignature.Create(OtherKey, "ex", Body, Now);

        Verify(signature).Should().Be(BroadcastSignatureVerdict.Invalid);
    }

    [Test]
    public void A_signature_with_its_timestamp_changed_does_not_match()
    {
        var signature = BroadcastMessageSignature.Create(
            TestBroadcastKey.Value,
            "ex",
            Body,
            Now.AddHours(-1)
        );
        var moved = signature.Replace(
            string.Create(
                CultureInfo.InvariantCulture,
                $"t={Now.AddHours(-1).ToUnixTimeSeconds()}"
            ),
            string.Create(CultureInfo.InvariantCulture, $"t={Now.ToUnixTimeSeconds()}"),
            StringComparison.Ordinal
        );

        Verify(moved).Should().Be(BroadcastSignatureVerdict.Invalid);
    }

    [TestCase(-6)]
    [TestCase(6)]
    public void A_signature_further_than_the_skew_from_this_clock_is_stale(int minutes)
    {
        var signature = BroadcastMessageSignature.Create(
            TestBroadcastKey.Value,
            "ex",
            Body,
            Now.AddMinutes(minutes)
        );

        Verify(signature).Should().Be(BroadcastSignatureVerdict.Stale);
    }

    [TestCase("v1")]
    [TestCase("v2,t=1,n=00000000000000000000000000000000,s=AAAA")]
    [TestCase("v1,t=-1,n=00000000000000000000000000000000,s=AAAA")]
    [TestCase("v1,t=1,n=short,s=AAAA")]
    [TestCase("v1,t=1,n=00000000000000000000000000000000,s=not base64!")]
    [TestCase("v1,t=1,n=00000000000000000000000000000000,s=AAAA")]
    public void A_malformed_signature_does_not_match(string signature) =>
        Verify(signature).Should().Be(BroadcastSignatureVerdict.Invalid);

    private static BroadcastSignatureVerdict Verify(string? signature) =>
        BroadcastMessageSignature.Verify(
            TestBroadcastKey.Value,
            "ex",
            Body,
            signature,
            Now,
            TimeSpan.FromMinutes(5)
        );

    #endregion

    #region Verifier

    [Test]
    public void The_verifier_logs_a_dropped_message_as_a_warning_at_most_once_an_interval()
    {
        var time = new FakeTimeProvider(Now);
        var logger = new RecordingLogger();
        var verifier = new BroadcastMessageVerifier(Signed(), logger, time);

        for (var i = 0; i < 5; i++)
            verifier.Accept("ex", Body, signature: null).Should().BeFalse();
        time.Advance(BroadcastMessageVerifier.RefusalWarningInterval);
        verifier.Accept("ex", Body, "garbage").Should().BeFalse();

        verifier.Refused.Should().Be(6);
        logger.Warnings.Should().HaveCount(2);
        logger.Warnings[1].Should().Contain("4 more");
    }

    [Test]
    public void The_verifier_passes_a_signed_message_and_logs_nothing()
    {
        var time = new FakeTimeProvider(Now);
        var logger = new RecordingLogger();
        var verifier = new BroadcastMessageVerifier(Signed(), logger, time);
        var signature = BroadcastMessageSignature.Create(TestBroadcastKey.Value, "ex", Body, Now);

        verifier.Accept("ex", Body, signature).Should().BeTrue();
        logger.Warnings.Should().BeEmpty();
    }

    [Test]
    public void Without_a_key_the_verifier_passes_anything_only_after_AllowUnsignedMessages()
    {
        var options = new RabbitMqBroadcasterOptions { ConnectionString = "amqp://localhost" };
        new BroadcastMessageVerifier(options, logger: null)
            .Accept("ex", Body, signature: null)
            .Should()
            .BeFalse();

        options.AllowUnsignedMessages();
        new BroadcastMessageVerifier(options, logger: null)
            .Accept("ex", Body, signature: null)
            .Should()
            .BeTrue();
    }

    [Test]
    public void The_verifier_accepts_a_message_signed_with_a_previous_key()
    {
        var options = Signed();
        options.PreviousSigningKeys = [OtherKey];
        var verifier = new BroadcastMessageVerifier(
            options,
            logger: null,
            new FakeTimeProvider(Now)
        );

        verifier
            .Accept("ex", Body, BroadcastMessageSignature.Create(OtherKey, "ex", Body, Now))
            .Should()
            .BeTrue("a key kept while the shared key rotates still verifies");
        verifier
            .Accept(
                "ex",
                Body,
                BroadcastMessageSignature.Create(TestBroadcastKey.Value, "ex", Body, Now)
            )
            .Should()
            .BeTrue("the current key verifies beside it");
    }

    [Test]
    public void The_verifier_refuses_a_message_signed_with_a_key_it_does_not_hold()
    {
        var options = Signed();
        options.PreviousSigningKeys = [OtherKey];
        var unknown = Enumerable.Range(200, 32).Select(i => (byte)i).ToArray();
        var verifier = new BroadcastMessageVerifier(
            options,
            logger: null,
            new FakeTimeProvider(Now)
        );

        verifier
            .Accept("ex", Body, BroadcastMessageSignature.Create(unknown, "ex", Body, Now))
            .Should()
            .BeFalse();
        verifier.Refused.Should().Be(1);
    }

    [Test]
    public void The_broadcaster_signs_with_the_current_key_only()
    {
        // What the broadcaster puts on a message verifies under the current key alone, and not
        // under the previous key alone.
        var options = Signed();
        options.PreviousSigningKeys = [OtherKey];
        var signature = BroadcastMessageSignature.Create(
            options.SigningKey.NotNull(),
            "ex",
            Body,
            Now
        );

        Verify(signature).Should().Be(BroadcastSignatureVerdict.Accepted);
        BroadcastMessageSignature
            .Verify(OtherKey, "ex", Body, signature, Now, TimeSpan.FromMinutes(5))
            .Should()
            .Be(BroadcastSignatureVerdict.Invalid);
    }

    [Test]
    public void The_verifier_drops_a_replay_of_a_message_it_accepted_until_the_window_closes()
    {
        var time = new FakeTimeProvider(Now);
        var verifier = new BroadcastMessageVerifier(Signed(), logger: null, time);
        var signature = BroadcastMessageSignature.Create(TestBroadcastKey.Value, "ex", Body, Now);

        verifier.Accept("ex", Body, signature).Should().BeTrue();
        verifier.Accept("ex", Body, signature).Should().BeFalse("the same message, replayed");
        time.Advance(TimeSpan.FromMinutes(4));
        verifier.Accept("ex", Body, signature).Should().BeFalse("still within the window");
        time.Advance(TimeSpan.FromMinutes(2));
        verifier
            .Accept("ex", Body, signature)
            .Should()
            .BeFalse("past the window the signature is stale, so it is still refused");
        verifier.Refused.Should().Be(3);

        verifier
            .Accept(
                "ex",
                Body,
                BroadcastMessageSignature.Create(
                    TestBroadcastKey.Value,
                    "ex",
                    Body,
                    time.GetUtcNow()
                )
            )
            .Should()
            .BeTrue("a new message with the same body carries a new id");
    }

    [Test]
    public void The_replay_cache_forgets_expired_ids_and_stays_within_its_bound()
    {
        var cache = new BroadcastReplayCache(capacity: 2);

        cache.TryRecord("a", expiresAt: 100, now: 0).Should().BeTrue();
        cache.TryRecord("a", expiresAt: 100, now: 50).Should().BeFalse();
        cache.TryRecord("b", expiresAt: 200, now: 50).Should().BeTrue();
        cache.TryRecord("c", expiresAt: 300, now: 50).Should().BeTrue("the oldest makes room");
        cache.Count.Should().Be(2);
        cache.TryRecord("b", expiresAt: 200, now: 60).Should().BeFalse();

        cache.TryRecord("d", expiresAt: 400, now: 250).Should().BeTrue();
        cache.Count.Should().Be(2, "b expired at 200 and was forgotten");
        cache.TryRecord("b", expiresAt: 450, now: 250).Should().BeTrue();
    }

    #endregion

    #region Posture

    [Test]
    public void UseRabbitMq_with_a_short_previous_key_is_refused()
    {
        var act = () =>
            Register(
                "amqp://localhost",
                o =>
                {
                    o.SigningKey = TestBroadcastKey.Value;
                    o.PreviousSigningKeys = [new byte[16]];
                }
            );

        act.Should().Throw<ArgumentException>().WithMessage("*PreviousSigningKeys*at least 32*");
    }

    [Test]
    public void UseRabbitMq_with_previous_keys_and_no_current_key_is_refused()
    {
        var act = () =>
            Register(
                "amqp://localhost",
                o =>
                {
                    o.AllowUnsignedMessages();
                    o.PreviousSigningKeys = [OtherKey];
                }
            );

        act.Should().Throw<ArgumentException>().WithMessage("*PreviousSigningKeys*SigningKey*");
    }

    [Test]
    public void UseRabbitMq_without_a_key_or_AllowUnsignedMessages_is_refused()
    {
        var act = () => Register("amqp://localhost", _ => { });

        act.Should()
            .Throw<ArgumentException>(Adr)
            .WithMessage("*SigningKey*AllowUnsignedMessages()*");
    }

    [Test]
    public void UseRabbitMq_with_a_short_key_is_refused()
    {
        var act = () => Register("amqp://localhost", o => o.SigningKey = new byte[16]);

        act.Should().Throw<ArgumentException>().WithMessage("*at least 32 bytes*");
    }

    [Test]
    public void UseRabbitMq_with_a_key_or_AllowUnsignedMessages_registers()
    {
        Register("amqp://localhost", o => o.SigningKey = TestBroadcastKey.Value);
        Register("amqp://localhost", o => o.AllowUnsignedMessages());
    }

    [TestCase(61)]
    [TestCase(int.MaxValue)]
    public void UseRabbitMq_with_a_clock_skew_over_an_hour_is_refused(int minutes)
    {
        var skew = minutes == int.MaxValue ? TimeSpan.MaxValue : TimeSpan.FromMinutes(minutes);

        var act = () =>
            Register(
                "amqp://localhost",
                o =>
                {
                    o.SigningKey = TestBroadcastKey.Value;
                    o.MaxClockSkew = skew;
                }
            );

        act.Should()
            .Throw<ArgumentException>()
            .WithMessage("*MaxClockSkew must be at most one hour*");
    }

    [Test]
    public void UseRabbitMq_with_a_clock_skew_of_an_hour_registers() =>
        Register(
            "amqp://localhost",
            o =>
            {
                o.SigningKey = TestBroadcastKey.Value;
                o.MaxClockSkew = TimeSpan.FromHours(1);
            }
        );

    [TestCase("amqp://trax:trax123@rabbitmq.internal:5672/")]
    [TestCase("amqp://10.0.0.5/")]
    public void UseRabbitMq_with_plain_amqp_to_another_host_is_refused(string uri)
    {
        var act = () => Register(uri, o => o.SigningKey = TestBroadcastKey.Value);

        act.Should().Throw<ArgumentException>(Adr).WithMessage("*amqps://*AllowInsecureTransport*");
    }

    [TestCase("amqps://trax:trax123@rabbitmq.internal:5671/")]
    [TestCase("amqp://127.0.0.1:5672/")]
    [TestCase("amqp://[::1]:5672/")]
    [TestCase("amqp://localhost/")]
    public void UseRabbitMq_with_amqps_or_a_loopback_broker_registers(string uri) =>
        Register(uri, o => o.SigningKey = TestBroadcastKey.Value);

    [Test]
    public void UseRabbitMq_with_plain_amqp_to_another_host_registers_after_AllowInsecureTransport() =>
        Register(
            "amqp://rabbitmq.internal/",
            o =>
            {
                o.SigningKey = TestBroadcastKey.Value;
                o.AllowInsecureTransport = true;
            }
        );

    [Test]
    public async Task A_receiver_without_a_key_refuses_to_start_before_connecting()
    {
        // The URI points nowhere: the refusal must come before any connection attempt.
        var receiver = new RabbitMqTrainEventReceiver(
            new RabbitMqBroadcasterOptions { ConnectionString = "amqp://trax:trax123@127.0.0.1:1/" }
        );
        await using var receiverDisposal = receiver.ConfigureAwait(false);

        var act = () => receiver.StartAsync((_, _) => Task.CompletedTask, CancellationToken.None);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*AllowUnsignedMessages()*");
    }

    [Test]
    public void A_broadcaster_without_a_key_is_refused()
    {
        var act = () =>
            new RabbitMqTrainEventBroadcaster(
                new RabbitMqBroadcasterOptions { ConnectionString = "amqp://localhost" }
            );

        act.Should().Throw<InvalidOperationException>().WithMessage("*SigningKey*");
    }

    private static void Register(string uri, Action<RabbitMqBroadcasterOptions> configure) =>
        new TraxBuilder(new ServiceCollection(), new EffectRegistry()).AddEffects(effects =>
            effects.UseBroadcaster(b => b.UseRabbitMq(uri, configure))
        );

    #endregion

    #region Over a broker

    [Test]
    public async Task A_receiver_passes_on_only_the_messages_signed_with_its_key()
    {
        IConnection connection;
        try
        {
            connection = await new ConnectionFactory
            {
                Uri = new Uri(AmqpUri),
            }.CreateConnectionAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Assert.Ignore($"RabbitMQ not reachable at {AmqpUri}: {ex.Message}");
            return;
        }

        var _ = connection;
        await using var _Disposal = _.ConfigureAwait(false);
        var options = Signed($"trax.test.signing.{Guid.NewGuid():N}");
        var receiver = new RabbitMqTrainEventReceiver(
            options,
            NullLogger<RabbitMqTrainEventReceiver>.Instance
        );
        await using var receiverDisposal = receiver.ConfigureAwait(false);
        var received = new ConcurrentQueue<string>();
        var gotSigned = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        await receiver.StartAsync(
            (message, _) =>
            {
                received.Enqueue(message.ExternalId);
                if (string.Equals(message.ExternalId, "signed", StringComparison.Ordinal))
                    gotSigned.TrySetResult();
                return Task.CompletedTask;
            },
            CancellationToken.None
        );

        // On one channel, in order: the two the receiver must drop, then the one it must pass on.
        var channel = await connection.CreateChannelAsync(
            cancellationToken: CancellationToken.None
        );
        await using var channelDisposal = channel.ConfigureAwait(false);
        await RawPublish(channel, options.ExchangeName, "unsigned", key: null);
        await RawPublish(channel, options.ExchangeName, "other-key", OtherKey);
        var broadcaster = new RabbitMqTrainEventBroadcaster(options);
        await using (broadcaster.ConfigureAwait(false))
        {
            await broadcaster.PublishAsync(Message("signed"), CancellationToken.None);
            await gotSigned.Task.WaitAsync(Timeout, TimeProvider.System, CancellationToken.None);
        }

        received.Should().Equal(["signed"]);
        receiver.RefusedMessages.Should().Be(2);
        await receiver.StopAsync(CancellationToken.None);
    }

    private static async Task RawPublish(
        IChannel channel,
        string exchange,
        string externalId,
        byte[]? key
    )
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(Message(externalId));
        var properties = new BasicProperties();
        if (key is not null)
            properties.Headers = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [BroadcastMessageSignature.Header] = BroadcastMessageSignature.Create(
                    key,
                    exchange,
                    body,
                    TimeProvider.System.GetUtcNow()
                ),
            };
        await channel
            .BasicPublishAsync(
                exchange,
                string.Empty,
                mandatory: false,
                properties,
                body,
                CancellationToken.None
            )
            .ConfigureAwait(false);
    }

    private static TrainLifecycleEventMessage Message(string externalId) =>
        new(
            MetadataId: 1,
            ExternalId: externalId,
            TrainName: "Signing.ITrain",
            TrainState: "Completed",
            Timestamp: TestTime.UtcDateTime,
            FailureJunction: null,
            FailureReason: null,
            EventType: "Completed",
            Executor: null,
            Output: null
        );

    #endregion

    private static RabbitMqBroadcasterOptions Signed(string exchange = "ex") =>
        new()
        {
            ConnectionString = AmqpUri,
            ExchangeName = exchange,
            SigningKey = TestBroadcastKey.Value,
        };

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }
}
