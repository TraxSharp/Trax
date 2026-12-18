using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;

namespace Trax.Client;

/// <summary>
/// Sends documents through an <see cref="ITraxTransport"/>, writing their variables and reading their data with
/// <see cref="TraxJson.Options"/>. Every answer is a value: data, the host's errors, or a transport failure.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/client-api/dotnet-client">SDK reference</seealso>
public sealed class TraxClient
{
    /// <summary>The default delays before subscribing again after the socket dropped a stream.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultResubscribeDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
    ];

    /// <summary>
    /// The default for <see cref="TraxClientOptions.MaxResubscribeAttempts"/>: a dropped stream is subscribed again
    /// five times in a row before it ends as <see cref="TraxStreamEndReason.Lost"/>.
    /// </summary>
    public const int DefaultMaxResubscribeAttempts = 5;

    /// <summary>
    /// The default for <see cref="TraxClientOptions.SubscriptionBufferSize"/>: the events
    /// <see cref="SubscribeAsync{TVariables, TResult}"/> holds for a loop that has not read them yet.
    /// </summary>
    public const int DefaultSubscriptionBufferSize = 256;

    private readonly ITraxTransport _transport;
    private readonly JsonSerializerOptions _json;
    private readonly IReadOnlyList<TimeSpan> _delays;
    private readonly int? _maxAttempts;
    private readonly int _bufferSize;
    private readonly TimeProvider _time;
    private readonly Func<double> _random;

    // A number from 0 to 1 for a resubscribe wait's jitter, when the options give no source of their own.
    private static double NextJitter() =>
        RandomNumberGenerator.GetInt32(int.MaxValue) / (double)int.MaxValue;

    /// <summary>Builds the client over <paramref name="transport"/>.</summary>
    /// <exception cref="ArgumentException">
    /// The app turned reflection-based serialization off, and <see cref="TraxClientOptions.Json"/> names no resolver.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// One of <see cref="TraxClientOptions.ResubscribeDelays"/> is below zero or longer than <see cref="int.MaxValue"/>
    /// milliseconds, <see cref="TraxClientOptions.MaxResubscribeAttempts"/> is below zero, or
    /// <see cref="TraxClientOptions.SubscriptionBufferSize"/> is below one or is <see cref="int.MaxValue"/>.
    /// </exception>
    public TraxClient(ITraxTransport transport, TraxClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        options ??= new TraxClientOptions();
        TraxHttpTransport.RequireDelays(
            options.ResubscribeDelays,
            "resubscribe delay",
            nameof(options)
        );
        if (options.MaxResubscribeAttempts is < 0)
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxResubscribeAttempts,
                "The most resubscribe attempts must not be below zero."
            );
        if (options.SubscriptionBufferSize is < 1 or int.MaxValue)
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.SubscriptionBufferSize,
                "The subscription buffer must hold at least one event, and fewer than int.MaxValue."
            );
        _transport = transport;
        _maxAttempts = options.MaxResubscribeAttempts;
        _bufferSize = options.SubscriptionBufferSize;
        _json = TraxJson.LeavingOutUnset(options.Json);
        _delays = options.ResubscribeDelays is { Count: > 0 } delays
            ? delays
            : DefaultResubscribeDelays;
        _time = options.Time ?? TimeProvider.System;
        _random = options.Random ?? NextJitter;
    }

    /// <summary>The transport the client sends through.</summary>
    public ITraxTransport Transport => _transport;

    /// <summary>
    /// Sends a query or mutation. Throws only when <paramref name="cancellationToken"/> is cancelled, for a
    /// subscription document, which <see cref="Subscribe{TVariables, TResult}"/> follows, or for variables that do not
    /// serialize to a JSON object (an <see cref="ArgumentException"/>, before anything is sent).
    /// </summary>
    public async Task<TraxAnswer<TResult>> SendAsync<TVariables, TResult>(
        TraxDocument<TVariables, TResult> document,
        TVariables variables,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Kind == TraxOperationKind.Subscription)
            throw new ArgumentException(
                $"{document.Name} is a subscription: follow it with Subscribe.",
                nameof(document)
            );
        var answer = await _transport
            .ExecuteAsync(new TraxRequest(document, VariablesOf(variables)), cancellationToken)
            .ConfigureAwait(false);
        return Read<TResult>(answer, document.ResultPath);
    }

    /// <summary>
    /// Follows a subscription until the returned handle is disposed. <paramref name="onEvent"/> gets each frame's data,
    /// and the stream's interruptions, resumptions and end, one call at a time. A frame with errors ends the stream. So
    /// does an <paramref name="onEvent"/> that throws: the stream is closed, and its last call is the
    /// <see cref="TraxStreamEvent{T}.Ended"/> whose <see cref="TraxStreamEvent{T}.Ended.Failure"/> names the exception.
    /// Throws an <see cref="ArgumentException"/> for a document that is not a subscription, or for variables that do
    /// not serialize to a JSON object.
    /// </summary>
    public IDisposable Subscribe<TVariables, TResult>(
        TraxDocument<TVariables, TResult> document,
        TVariables variables,
        Action<TraxStreamEvent<TResult>> onEvent
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(onEvent);
        if (document.Kind != TraxOperationKind.Subscription)
            throw new ArgumentException(
                $"{document.Name} is not a subscription: send it with SendAsync.",
                nameof(document)
            );
        var stream = new Stream<TResult>(
            this,
            new TraxRequest(document, VariablesOf(variables)),
            onEvent
        );
        stream.Open();
        return stream;
    }

    /// <summary>
    /// Follows a subscription for as long as it is enumerated: each event <see cref="Subscribe{TVariables, TResult}"/>
    /// would hand its handler, in order, the last always an <see cref="TraxStreamEvent{T}.Ended"/>, after which the
    /// enumeration ends. Its <see cref="TraxStreamEvent{T}.Ended.Reason"/> says whether to fall back to reading:
    /// <see cref="TraxStreamEndReason.Refused"/> or <see cref="TraxStreamEndReason.Lost"/>. Leaving the loop early, or
    /// cancelling <paramref name="cancellationToken"/>, ends the subscription; the cancellation is thrown as an
    /// <see cref="OperationCanceledException"/>. Events wait in memory until the loop reads them, up to
    /// <see cref="TraxClientOptions.SubscriptionBufferSize"/>: a loop that falls further behind is handed the events
    /// held, then an <see cref="TraxStreamEvent{T}.Ended"/> whose reason is <see cref="TraxStreamEndReason.Lost"/>, and
    /// reads again what it missed. Throws an
    /// <see cref="ArgumentException"/>, before anything is sent, for a document that is not a subscription or for
    /// variables that do not serialize to a JSON object.
    /// </summary>
    public IAsyncEnumerable<TraxStreamEvent<TResult>> SubscribeAsync<TVariables, TResult>(
        TraxDocument<TVariables, TResult> document,
        TVariables variables,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Kind != TraxOperationKind.Subscription)
            throw new ArgumentException(
                $"{document.Name} is not a subscription: send it with SendAsync.",
                nameof(document)
            );
        return Follow<TResult>(
            new TraxRequest(document, VariablesOf(variables)),
            cancellationToken
        );
    }

    // One stream, read through a channel: subscribed on the first MoveNextAsync, ended when the loop leaves. The
    // channel holds the buffer's events and one more, the end, which always fits. The socket's sinks are called on its
    // receive loop, which every subscription over the connection shares, so a full buffer cannot make it wait: an
    // event past the buffer ends the stream as lost instead, which the loop reads after the events held.
    private async IAsyncEnumerable<TraxStreamEvent<TResult>> Follow<TResult>(
        TraxRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var held = _bufferSize;
        var behind = false;
        var events = Channel.CreateBounded<TraxStreamEvent<TResult>>(
            new BoundedChannelOptions(held + 1)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait,
            }
        );
        var stream = new Stream<TResult>(
            this,
            request,
            e =>
            {
                // One event at a time (Deliver holds its lock), and the loop only takes events out: the count cannot
                // rise between the test and the write. Once one event was not kept, none after it is, so the loop
                // never reads past a gap before the end.
                if (e is not TraxStreamEvent<TResult>.Ended)
                {
                    behind = behind || events.Reader.Count >= held;
                    if (behind)
                        throw new StreamFellBehindException(held);
                }
                events.Writer.TryWrite(e);
            }
        );
        using (stream)
        {
            stream.Open();
            for (; ; )
            {
                var next = await events.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                yield return next;
                if (next is TraxStreamEvent<TResult>.Ended)
                    yield break;
            }
        }
    }

    private JsonObject VariablesOf<TVariables>(TVariables variables)
    {
        if (variables is null or TraxNoVariables)
            return new JsonObject();
        JsonNode? written;
        try
        {
            written = JsonSerializer.SerializeToNode(variables, TypeInfo<TVariables>());
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            throw new ArgumentException(
                $"The variables could not be written: {ex.Message}",
                nameof(variables),
                ex
            );
        }
        return written as JsonObject
            ?? throw new ArgumentException(
                "The variables must serialize to a JSON object.",
                nameof(variables)
            );
    }

    // The contract for T from the client's options: no reflection of its own, so a source-generated context is enough.
    private JsonTypeInfo<T> TypeInfo<T>() => (JsonTypeInfo<T>)_json.GetTypeInfo(typeof(T));

    // Reads the answer's data at `path` (TraxDocument.ResultPath) into TResult.
    private TraxAnswer<TResult> Read<TResult>(TraxAnswer answer, IReadOnlyList<string> path)
    {
        if (answer.Failure is not null)
            return new TraxAnswer<TResult> { Failure = answer.Failure };
        // No data and no error (`data: null`, `errors: []`): neither a result nor a refusal.
        if (answer.Data is null && answer.Errors.Count == 0)
            return new TraxAnswer<TResult>
            {
                Failure = new TraxTransportFailure(
                    "The host answered with neither data nor an error."
                ),
            };
        if (!TryWalk(answer.Data, path, out var data))
            return new TraxAnswer<TResult>
            {
                Errors = answer.Errors,
                Failure = new TraxTransportFailure(
                    $"The host's answer does not fit the document's result: data.{string.Join('.', path)} "
                        + "does not lead to a value."
                ),
            };
        try
        {
            return new TraxAnswer<TResult>
            {
                Data = data is null ? default : data.Deserialize(TypeInfo<TResult>()),
                Errors = answer.Errors,
            };
        }
        catch (Exception ex)
        {
            // JsonException for data of another shape; NotSupportedException or InvalidOperationException for a
            // result the options cannot read at all. Either way the answer did not fit, and only this one fails.
            return new TraxAnswer<TResult>
            {
                Errors = answer.Errors,
                Failure = new TraxTransportFailure(
                    $"The host's answer does not fit the document's result: {ex.Message}"
                ),
            };
        }
    }

    // The value at `path` below `data`: null when a null is met on the way, false when something that is not an object
    // is.
    private static bool TryWalk(JsonNode? data, IReadOnlyList<string> path, out JsonNode? value)
    {
        value = data;
        foreach (var key in path)
        {
            if (value is null)
                return true;
            if (value is not JsonObject node)
                return false;
            value = node[key];
        }
        return true;
    }

    // One followed stream: subscribes again after an interruption, until it ends or is disposed.
    private sealed class Stream<TResult>(
        TraxClient client,
        TraxRequest request,
        Action<TraxStreamEvent<TResult>> onEvent
    ) : ISubscriptionSink, IDisposable
    {
        private readonly Lock _gate = new();

        // Held while onEvent runs, so it is never called from two threads at once.
        private readonly Lock _deliver = new();
        private bool _wanted = true;
        private bool _ended;
        private bool _interrupted;
        private int _attempt;

        // Resubscribes since a subscription last delivered a frame; past the client's most, the stream is lost. A
        // subscription that starts and drops before a frame does not count it again.
        private int _tries;
        private IDisposable? _current;
        private CancellationTokenSource? _timer;

        // Subscribes; after a delay, `fired` is the source of the delay that ended.
        public void Open(CancellationTokenSource? fired = null)
        {
            lock (_gate)
            {
                // The delay's source is this one's to let go of unless a disposal or a later delay took it, which
                // cancels and disposes it itself.
                if (fired is not null && ReferenceEquals(_timer, fired))
                {
                    _timer = null;
                    fired.Dispose();
                }
                if (!_wanted || _ended)
                    return;
            }
            var current = client._transport.Subscribe(request, this);
            bool close;
            lock (_gate)
            {
                close = !_wanted || _ended;
                if (!close)
                    _current = current;
            }
            if (close)
                current.Dispose();
        }

        public void Started()
        {
            bool resumed;
            lock (_gate)
            {
                if (!_wanted || _ended)
                    return;
                resumed = _interrupted;
                _interrupted = false;
            }
            if (resumed)
                Deliver(new TraxStreamEvent<TResult>.Resumed());
        }

        public void Next(JsonObject value)
        {
            TraxAnswer? frame;
            try
            {
                frame = TraxAnswer.Of(value);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // A member given twice. The host would send the same again, so the stream ends rather than resubscribing.
                frame = null;
            }
            var answer = client.Read<TResult>(
                frame ?? TraxAnswer.Failed("The host sent a frame that is not a GraphQL result."),
                request.Document.ResultPath
            );
            if (answer.Failure is not null || answer.Errors.Count > 0)
            {
                End(answer.Errors, answer.Failure);
                return;
            }
            // Data with a null where the document's result is: a frame that carries nothing to deliver.
            if (answer.Data is null)
            {
                End(
                    [],
                    new TraxTransportFailure(
                        $"The host sent a frame with no value at data.{string.Join('.', request.Document.ResultPath)}."
                    )
                );
                return;
            }
            // A host that accepts the subscribe and drops it at once has not settled down; one that delivered a frame has,
            // and the resubscribe delays and the tries in a row start over.
            lock (_gate)
            {
                _attempt = 0;
                _tries = 0;
            }
            Deliver(new TraxStreamEvent<TResult>.Next(answer.Data));
        }

        public void Error(Exception error)
        {
            switch (error)
            {
                case SubscriptionErrorException refused:
                    IReadOnlyList<TraxGraphQLError> errors;
                    try
                    {
                        errors = TraxGraphQLError.ListOf(refused.Errors);
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                    {
                        // A member given twice, as in a frame of the same kind: the host would send the same again.
                        End(
                            [],
                            new TraxTransportFailure(
                                $"The host ended the stream with errors this client cannot read: {ex.Message}"
                            )
                        );
                        return;
                    }
                    End(
                        errors,
                        errors.Count == 0 ? new TraxTransportFailure(refused.Message) : null,
                        TraxStreamEndReason.Refused
                    );
                    return;
                case SocketClosedException { Refused: true } closed:
                    End(
                        [],
                        new TraxTransportFailure(closed.Message, closed.HttpStatus)
                        {
                            CloseStatus = closed.CloseStatus,
                        },
                        TraxStreamEndReason.Refused
                    );
                    return;
                case SocketUnavailableException:
                    End([], new TraxTransportFailure(error.Message));
                    return;
                default:
                    Again(error.Message);
                    return;
            }
        }

        public void Complete() => End([], failure: null);

        // Ends the stream; with no reason, Completed when neither errors nor a failure is given and Failed otherwise.
        private void End(
            IReadOnlyList<TraxGraphQLError> errors,
            TraxTransportFailure? failure,
            TraxStreamEndReason? reason = null
        )
        {
            IDisposable? close;
            lock (_gate)
            {
                if (!_wanted || _ended)
                    return;
                _ended = true;
                close = _current;
                _current = null;
            }
            close?.Dispose();
            var ended = new TraxStreamEvent<TResult>.Ended(errors, failure);
            Deliver(reason is { } given ? ended with { Reason = given } : ended, last: true);
        }

        // Hands one event to onEvent, unless the stream is over. A handler that throws ends the stream, so it is told
        // rather than losing every event after; a throw from the last event has nowhere left to go.
        private void Deliver(TraxStreamEvent<TResult> streamEvent, bool last = false)
        {
            Exception? thrown = null;
            lock (_deliver)
            {
                lock (_gate)
                    if (!_wanted || (_ended && !last))
                        return;
                try
                {
                    onEvent(streamEvent);
                }
                catch (Exception ex) when (!last)
                {
                    thrown = ex;
                }
                catch (Exception)
                {
                    // The stream is over and its handler was told; there is nobody left to tell.
                }
            }
            if (thrown is StreamFellBehindException behind)
                End([], new TraxTransportFailure(behind.Message), TraxStreamEndReason.Lost);
            else if (thrown is not null)
                End([], new TraxTransportFailure($"The stream's handler threw: {thrown.Message}"));
        }

        // The socket dropped the stream: say so once, and subscribe again after the next delay; or, past the client's
        // most tries since a subscription last delivered a frame, end it as lost.
        private void Again(string reason)
        {
            bool lost;
            int tries;
            lock (_gate)
            {
                tries = _tries;
                lost = client._maxAttempts is { } most && tries >= most;
            }
            if (lost)
            {
                End(
                    [],
                    new TraxTransportFailure(
                        string.Create(
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"The stream was lost: it could not be subscribed again after {tries} tries: {reason}"
                        )
                    ),
                    TraxStreamEndReason.Lost
                );
                return;
            }
            IDisposable? close;
            TimeSpan delay;
            CancellationTokenSource? previous;
            CancellationTokenSource source;
            CancellationToken timer;
            bool first;
            lock (_gate)
            {
                if (!_wanted || _ended)
                    return;
                close = _current;
                _current = null;
                first = !_interrupted;
                _interrupted = true;
                delay = Backoff.Delay(client._delays, _attempt, client._random);
                _attempt++;
                _tries++;
                // A delay already pending is replaced, so the stream is subscribed again once.
                previous = _timer;
                source = _timer = new CancellationTokenSource();
                timer = source.Token;
            }
            close?.Dispose();
            if (first)
                Deliver(new TraxStreamEvent<TResult>.Interrupted(reason));
            _ = CancelAndDisposeAsync(previous);
            _ = Task.Delay(delay, client._time, timer)
                .ContinueWith(
                    t =>
                    {
                        if (!t.IsCanceled)
                            Reopen(source);
                    },
                    TaskScheduler.Default
                );
        }

        // Subscribes again after a delay. A transport whose Subscribe throws has no stream to follow: the stream ends
        // with the failure, as it does on a socket that was disposed.
        private void Reopen(CancellationTokenSource fired)
        {
            try
            {
                Open(fired);
            }
            catch (Exception ex)
            {
                End(
                    [],
                    new TraxTransportFailure(
                        $"The stream could not be subscribed again: the transport's Subscribe threw: {ex.Message}"
                    )
                );
            }
        }

        public void Dispose()
        {
            IDisposable? close;
            CancellationTokenSource? timer;
            lock (_gate)
            {
                _wanted = false;
                close = _current;
                _current = null;
                timer = _timer;
                _timer = null;
            }
            _ = CancelAndDisposeAsync(timer);
            close?.Dispose();
        }

        // The token was taken before the source is disposed, and is cancelled first: a delay waiting on it ends. The
        // token reads as cancelled once CancelAsync returns; the delay's callback runs on the thread pool, and the
        // source is disposed after it.
        private static async Task CancelAndDisposeAsync(CancellationTokenSource? timer)
        {
            if (timer is null)
                return;
            await timer.CancelAsync().ConfigureAwait(false);
            timer.Dispose();
        }
    }
}
