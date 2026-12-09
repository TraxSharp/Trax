using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Trax.Effect.Services.TrainEventBroadcaster;

namespace Trax.Effect.Broadcaster.RabbitMQ;

/// <summary>
/// Receives train lifecycle events from a RabbitMQ fanout exchange.
/// Each receiver instance creates its own exclusive, auto-delete queue
/// so multiple hub instances can independently consume all events.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/use-rabbit-mq">SDK reference</seealso>
public class RabbitMqTrainEventReceiver : ITrainEventReceiver
{
    private readonly RabbitMqBroadcasterOptions _options;
    private readonly ILogger<RabbitMqTrainEventReceiver>? _logger;
    private readonly BroadcastMessageVerifier _verifier;

    private IConnection? _connection;
    private IChannel? _channel;
    private string? _queueName;

    /// <summary>
    /// Creates a receiver for the exchange and connection named in <paramref name="options"/>.
    /// Opens no connection until <see cref="StartAsync"/>.
    /// </summary>
    /// <param name="options">The connection URI, exchange name and prefetch count.</param>
    /// <param name="logger">Optional logger for start, stop and handler failures.</param>
    public RabbitMqTrainEventReceiver(
        RabbitMqBroadcasterOptions options,
        ILogger<RabbitMqTrainEventReceiver>? logger = null
    )
        : this(options, logger, time: null) { }

    internal RabbitMqTrainEventReceiver(
        RabbitMqBroadcasterOptions options,
        ILogger<RabbitMqTrainEventReceiver>? logger,
        TimeProvider? time
    )
    {
        _options = options;
        _logger = logger;
        _verifier = new BroadcastMessageVerifier(options, logger, time);
    }

    /// <summary>Messages dropped for a missing, wrong or stale signature. For tests.</summary>
    internal long RefusedMessages => _verifier.Refused;

    /// <summary>
    /// Connects, declares the train fanout exchange, binds a new exclusive auto-delete queue to it
    /// (and to the junction exchange, on a channel of its own, when
    /// <see cref="BindJunctionExchange"/>), and
    /// starts consuming, passing each deserialized event to <paramref name="handler"/>.
    /// </summary>
    /// <param name="handler">
    /// Called once per event. A delivery is acknowledged after the handler returns; if the handler
    /// or deserialization throws, the error is logged and the delivery is rejected without requeue,
    /// so that event is lost to this receiver. A body that deserializes to null is acknowledged and
    /// skipped. With a <see cref="RabbitMqBroadcasterOptions.SigningKey"/>, a delivery whose
    /// signature is missing, does not match, or is older than
    /// <see cref="RabbitMqBroadcasterOptions.MaxClockSkew"/> never reaches the handler: it is
    /// rejected without requeue and logged, as a warning at most once a minute.
    /// </param>
    /// <param name="ct">Cancels the startup calls, and is also the token passed to every handler call.</param>
    /// <exception cref="InvalidOperationException">
    /// <see cref="RabbitMqBroadcasterOptions.PrefetchCount"/> is 0; there is no
    /// <see cref="RabbitMqBroadcasterOptions.SigningKey"/> and
    /// <see cref="RabbitMqBroadcasterOptions.AllowUnsignedMessages"/> was not called, or the key is
    /// too short; or the broker is not loopback and not <c>amqps://</c> without
    /// <see cref="RabbitMqBroadcasterOptions.AllowInsecureTransport"/>.
    /// </exception>
    /// <remarks>
    /// Calling it again, as <c>TrainEventReceiverService</c> does when it retries a failed start,
    /// first closes and disposes the connection and channel the previous call opened. A call that
    /// fails partway closes and disposes what it opened before the exception reaches the caller.
    /// </remarks>
    public async Task StartAsync(
        Func<TrainLifecycleEventMessage, CancellationToken, Task> handler,
        CancellationToken ct
    )
    {
        if (_options.PrefetchCount == 0)
        {
            throw new InvalidOperationException(
                "RabbitMqBroadcasterOptions.PrefetchCount must be at least 1. "
                    + "A prefetch count of 0 means no limit, which lets unacknowledged events pile up "
                    + "in the receiving process."
            );
        }

        if (_options.Problem() is { } problem)
            throw new InvalidOperationException(problem);

        await ReleaseAsync().ConfigureAwait(false);

        try
        {
            await OpenAsync(handler, ct).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseAsync().ConfigureAwait(false);
            throw;
        }

        _logger?.LogInformation(
            "RabbitMQ receiver started on exchange {Exchange}, queue {Queue}.",
            _options.ExchangeName,
            _queueName
        );

        if (_options.SigningKey is null)
            _logger?.LogWarning(
                "RabbitMQ receiver on exchange {Exchange} accepts unsigned messages "
                    + "(AllowUnsignedMessages): anyone who can publish to the exchange can send it events.",
                _options.ExchangeName
            );

        if (_options.InsecureTransportInUse)
            _logger?.LogWarning(
                "RabbitMQ receiver reaches its broker without TLS (AllowInsecureTransport): the "
                    + "broker credentials and every event cross the network in cleartext."
            );
    }

    private async Task OpenAsync(
        Func<TrainLifecycleEventMessage, CancellationToken, Task> handler,
        CancellationToken ct
    )
    {
        var factory = _options.CreateConnectionFactory();
        _connection = await factory.CreateConnectionAsync(ct).ConfigureAwait(false);
        _channel = await _connection
            .CreateChannelAsync(cancellationToken: ct)
            .ConfigureAwait(false);
        var channel = _channel;

        // Bound how many deliveries the broker pushes before this receiver acknowledges them.
        await _channel
            .BasicQosAsync(
                prefetchSize: 0,
                prefetchCount: _options.PrefetchCount,
                global: false,
                cancellationToken: ct
            )
            .ConfigureAwait(false);

        await DeclareExchangeAsync(_channel, ct).ConfigureAwait(false);

        var queueDeclareResult = await _channel
            .QueueDeclareAsync(
                queue: string.Empty,
                durable: false,
                exclusive: true,
                autoDelete: true,
                cancellationToken: ct
            )
            .ConfigureAwait(false);
        _queueName = queueDeclareResult.QueueName;

        await _channel
            .QueueBindAsync(
                queue: _queueName,
                exchange: _options.ExchangeName,
                routingKey: string.Empty,
                cancellationToken: ct
            )
            .ConfigureAwait(false);

        if (BindJunctionExchange)
            await BindJunctionsAsync(_connection, _queueName, ct).ConfigureAwait(false);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, ea) => ReceiveAsync(channel, ea, handler, ct);

        await _channel
            .BasicConsumeAsync(
                queue: _queueName,
                autoAck: false,
                consumer: consumer,
                cancellationToken: ct
            )
            .ConfigureAwait(false);
    }

    private Task DeclareExchangeAsync(IChannel channel, CancellationToken ct) =>
        channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            cancellationToken: ct
        );

    // Verifies, reads and hands on one delivery, then acknowledges it; a delivery that fails
    // verification or handling is nacked without requeue.
    private async Task ReceiveAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        Func<TrainLifecycleEventMessage, CancellationToken, Task> handler,
        CancellationToken ct
    )
    {
        try
        {
            var signature = BroadcastMessageSignature.Read(ea.BasicProperties.Headers);
            if (!_verifier.Accept(ea.Exchange, ea.Body.Span, signature))
            {
                await channel
                    .BasicNackAsync(
                        ea.DeliveryTag,
                        multiple: false,
                        requeue: false,
                        cancellationToken: ct
                    )
                    .ConfigureAwait(false);
                return;
            }

            var message = JsonSerializer.Deserialize<TrainLifecycleEventMessage>(ea.Body.Span);

            if (message is not null && FromItsExchange(message, ea.Exchange))
            {
                await handler(message, ct).ConfigureAwait(false);
            }

            await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error processing lifecycle event from RabbitMQ.");
            await channel
                .BasicNackAsync(
                    ea.DeliveryTag,
                    multiple: false,
                    requeue: false,
                    cancellationToken: ct
                )
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether this receiver declares the junction exchange and binds its queue to it. Set by
    /// <c>UseRabbitMq</c> to whether the host has an <c>IJunctionEventHandler</c>; true when the
    /// receiver is constructed directly.
    /// </summary>
    internal bool BindJunctionExchange { get; init; } = true;

    // On a channel of its own: a junction exchange the broker refuses closes that channel, never
    // the one the train events arrive on.
    private async Task BindJunctionsAsync(
        IConnection connection,
        string queue,
        CancellationToken ct
    )
    {
        var junctions = _options.EffectiveJunctionExchangeName;
        try
        {
            var channel = await connection
                .CreateChannelAsync(cancellationToken: ct)
                .ConfigureAwait(false);
            await using var channelDisposal = channel.ConfigureAwait(false);
            await channel
                .ExchangeDeclareAsync(
                    exchange: junctions,
                    type: ExchangeType.Fanout,
                    durable: true,
                    autoDelete: false,
                    cancellationToken: ct
                )
                .ConfigureAwait(false);
            await channel
                .QueueBindAsync(
                    queue: queue,
                    exchange: junctions,
                    routingKey: string.Empty,
                    cancellationToken: ct
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger?.LogWarning(
                ex,
                "RabbitMQ receiver could not bind to the junction exchange {Exchange}; it receives "
                    + "no junction events until it restarts. Train events are not affected.",
                junctions
            );
        }
    }

    // A train event arrives only from the train exchange, a junction event only from the junction
    // exchange; anything else was published where it does not belong and is dropped.
    private bool FromItsExchange(TrainLifecycleEventMessage message, string exchange)
    {
        var junction =
            message.Junction is not null
            || TrainLifecycleEventMessage.IsJunctionEvent(message.EventType);
        var expected = junction ? _options.EffectiveJunctionExchangeName : _options.ExchangeName;

        if (string.Equals(exchange, expected, StringComparison.Ordinal))
            return true;

        _logger?.LogWarning(
            "RabbitMQ receiver dropped {EventType} for train {TrainName}: a {Kind} event arrived "
                + "from exchange {Exchange}, not {Expected}.",
            message.EventType,
            message.TrainName,
            junction ? "junction" : "train",
            exchange,
            expected
        );
        return false;
    }

    /// <summary>
    /// Deletes this receiver's queue and closes the channel and connection if they are open.
    /// Does not dispose them; <see cref="DisposeAsync"/> does. A channel or connection the broker
    /// has already closed, including one it closes while this runs, is left as it is: the queue
    /// is exclusive and auto-delete, so the broker removes it with the connection. A call the
    /// client library cancels because its channel shut, or that <paramref name="ct"/> cancels, is
    /// skipped too: a stop that throws aborts the host rather than stopping it.
    /// </summary>
    /// <param name="ct">Cancels the close calls.</param>
    public async Task StopAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true })
        {
            if (_queueName is not null)
                await IgnoringClosed(() =>
                        _channel.QueueDeleteAsync(_queueName, cancellationToken: ct)
                    )
                    .ConfigureAwait(false);

            await IgnoringClosed(() => _channel.CloseAsync(cancellationToken: ct))
                .ConfigureAwait(false);
        }

        if (_connection is { IsOpen: true })
            await IgnoringClosed(() => _connection.CloseAsync(cancellationToken: ct))
                .ConfigureAwait(false);

        _logger?.LogInformation("RabbitMQ receiver stopped.");
    }

    /// <summary>
    /// Closes the channel and connection if still open, then disposes both. Tolerates either
    /// having been closed by the broker already.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    // Closes the channel and connection if still open, disposes both, and forgets them.
    private async Task ReleaseAsync()
    {
        var channel = _channel;
        var connection = _connection;
        _channel = null;
        _connection = null;
        _queueName = null;

        if (channel is not null)
        {
            if (channel.IsOpen)
                await IgnoringClosed(() =>
                        channel.CloseAsync(cancellationToken: CancellationToken.None)
                    )
                    .ConfigureAwait(false);
            channel.Dispose();
        }

        if (connection is not null)
        {
            if (connection.IsOpen)
                await IgnoringClosed(() =>
                        connection.CloseAsync(cancellationToken: CancellationToken.None)
                    )
                    .ConfigureAwait(false);
            connection.Dispose();
        }
    }

    // IsOpen is only a snapshot: the broker can close the connection between the check and the
    // call, and the client library cancels an RPC still waiting when its channel shuts. Shutting
    // down something already shut down is not an error, and neither is running out of time to.
    private async Task IgnoringClosed(Func<Task> close)
    {
        try
        {
            await close().ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex
                    is AlreadyClosedException
                        or ObjectDisposedException
                        or OperationCanceledException
            )
        {
            _logger?.LogDebug(ex, "RabbitMQ receiver connection was already closed.");
        }
    }
}
