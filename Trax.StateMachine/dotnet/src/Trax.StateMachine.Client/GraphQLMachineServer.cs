using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Trax.Client;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Client;

/// <summary>
/// The <see cref="IMachineServer"/> over a host's typed <c>machines</c> root: each operation is a persisted document of
/// the host's client manifest, sent by its id with its values as variables, and the change stream is the machine's
/// <c>&lt;machine&gt;Changed</c> subscription, subscribed by its id over an <see cref="ISubscriptionSocket"/>.
/// </summary>
/// <remarks>
/// A refusal is an answer, and so is <c>CLIENT_OUTDATED</c> or <c>SERVER_OUTDATED</c>, the host's answer to a document of
/// another version of the machine. Any other GraphQL error, an HTTP status other than success, or a request that does
/// not complete, throws: the controller reports it as a transport failure.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/dotnet-client">SDK reference</seealso>
public sealed partial class GraphQLMachineServer : IMachineServer
{
    /// <summary>The default delays before subscribing again after a stream ended without a reason.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultResubscribeDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
    ];

    /// <summary>
    /// The default for <see cref="GraphQLMachineServerOptions.MaxResubscribeAttempts"/>: a dropped stream is subscribed
    /// again five times in a row before it ends as <see cref="StreamEndReason.Lost"/>.
    /// </summary>
    public const int DefaultMaxResubscribeAttempts = 5;

    /// <summary>How long one request may take before it fails, by default: 30 seconds.</summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);

    private const string ChangedOperation = "changed";
    private static readonly string ClientOutdated = RefusalCode.ClientOutdated.ToWire();
    private static readonly string ServerOutdated = RefusalCode.ServerOutdated.ToWire();

    // The GraphQL error codes a host refuses one subscription with on a socket it accepted (an expired token, an
    // anonymous socket), and the code each stops the controller with. Subscribing again would get the same answer.
    private static readonly IReadOnlyDictionary<string, string> RefusedErrors = new Dictionary<
        string,
        string
    >(StringComparer.Ordinal)
    {
        ["TRAX_AUTHORIZATION"] = RefusalCode.Forbidden.ToWire(),
        ["AUTH_NOT_AUTHENTICATED"] = RefusalCode.Unauthenticated.ToWire(),
        ["AUTH_NOT_AUTHORIZED"] = RefusalCode.Forbidden.ToWire(),
    };

    private readonly GraphQLMachineServerOptions _options;
    private readonly MachineShape _shape;
    private readonly string _field;
    private readonly string _pushField;
    private readonly IReadOnlyDictionary<string, Document> _documents;
    private readonly Document _changed;
    private readonly IReadOnlyList<TimeSpan> _resubscribeDelays;
    private readonly int? _maxResubscribeAttempts;
    private readonly IReadOnlySet<string> _terminal;
    private readonly TimeProvider _time;
    private readonly Func<double> _random;

    // A number from 0 to 1 for a resubscribe wait's jitter, when the options give no source of their own.
    private static double NextJitter() =>
        RandomNumberGenerator.GetInt32(int.MaxValue) / (double)int.MaxValue;

    private sealed record Document(string Id, IReadOnlySet<string> Variables);

    /// <summary>Builds the server for one machine.</summary>
    /// <exception cref="ArgumentException">
    /// The machine lists no documents, or no <c>changed</c> document, or the endpoint is relative and the client has no
    /// base address, or it is not <c>https</c> on a host that is not loopback and
    /// <see cref="GraphQLMachineServerOptions.AllowInsecureTransport"/> is not set, or the client follows redirects, or
    /// its handler is one the server cannot check and <see cref="GraphQLMachineServerOptions.HandlerFollowsNoRedirects"/>
    /// is not set.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="GraphQLMachineServerOptions.RequestTimeout"/> is neither infinite nor between zero, exclusive, and
    /// <see cref="int.MaxValue"/> milliseconds, or one of <see cref="GraphQLMachineServerOptions.ResubscribeDelays"/>
    /// is below zero or longer than <see cref="int.MaxValue"/> milliseconds, or
    /// <see cref="GraphQLMachineServerOptions.MaxResubscribeAttempts"/> is below zero, or
    /// <see cref="GraphQLMachineServerOptions.MaxResponseSize"/> is zero or less.
    /// </exception>
    public GraphQLMachineServer(GraphQLMachineServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        _options = options;
        _shape = MachineShape.Of(options.Machine);
        _field = MachineField(_shape.Id);
        _pushField = _field + "Changed";
        if (options.Machine.Documents.Count == 0)
            throw new ArgumentException(
                $"The machine '{_shape.Id}' has no persisted documents. Export the host's client manifest "
                    + "(--trax-export-client) and pass its machine: a client sends only the ids the host registered.",
                nameof(options)
            );
        _documents = options.Machine.Documents.ToDictionary(
            d => d.Operation,
            d => new Document(
                d.Id,
                DeclaredVariable
                    .Matches(d.Document)
                    .Select(m => m.Groups["name"].Value)
                    .ToHashSet(StringComparer.Ordinal)
            ),
            StringComparer.Ordinal
        );
        _changed =
            _documents.GetValueOrDefault(ChangedOperation)
            ?? throw new ArgumentException(
                $"The documents of '{_shape.Id}' have no {ChangedOperation} document. Export them again from the host's manifest.",
                nameof(options)
            );
        _resubscribeDelays = options.ResubscribeDelays is { Count: > 0 } delays
            ? delays
            : DefaultResubscribeDelays;
        _maxResubscribeAttempts = options.MaxResubscribeAttempts;
        _terminal = (options.TerminalStreamErrors ?? []).ToHashSet(StringComparer.Ordinal);
        _time = options.Time ?? TimeProvider.System;
        _random = options.Random ?? NextJitter;
    }

    private static void ValidateOptions(GraphQLMachineServerOptions options)
    {
        TraxHttpTransport.RequireSize(
            options.MaxResponseSize,
            "largest response size",
            nameof(options)
        );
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
        TraxHttpTransport.RequireTimeout(
            options.RequestTimeout,
            "request timeout",
            nameof(options)
        );
        TransportSecurity.RequireNoRedirects(
            options.Http,
            options.HandlerFollowsNoRedirects,
            nameof(options)
        );
        TransportSecurity.RequireSecure(
            options.Endpoint.IsAbsoluteUri || options.Http?.BaseAddress is not { } baseAddress
                ? options.Endpoint
                : new Uri(baseAddress, options.Endpoint),
            options.AllowInsecureTransport,
            Uri.UriSchemeHttps,
            nameof(options)
        );
    }

    /// <inheritdoc/>
    public Task<ServerAnswer> StartAsync(
        JsonNode? input,
        string requestId,
        CancellationToken cancellationToken = default
    ) =>
        RunAsync(
            "start",
            new JsonObject { ["input"] = input, ["requestId"] = requestId },
            cancellationToken
        );

    /// <inheritdoc/>
    /// <remarks>
    /// A trigger the machine does not declare as an event is refused without a request, with the code the engine's
    /// advance refuses it with (<c>NO_TRANSITION</c>, <c>OUTCOME_BOUND</c> or <c>TIMER_BOUND</c>), and so is one whose
    /// field is named like one of the machine's own operations (<c>start</c>, <c>get</c>, <c>discard</c>,
    /// <c>changed</c>), which no host serves as an event (<c>NO_TRANSITION</c>).
    /// </remarks>
    public Task<ServerAnswer> EventAsync(
        string id,
        string trigger,
        JsonNode? input,
        string requestId,
        string? clientResult,
        CancellationToken cancellationToken = default
    )
    {
        if (_shape.Undeclared(trigger) is (var code, var message))
            return Task.FromResult(ServerAnswer.Refused(code.ToWire(), message));
        var field = EventField(trigger);
        if (MachineShape.Operations.Contains(field))
            return Task.FromResult(
                ServerAnswer.Refused(
                    RefusalCode.NoTransition.ToWire(),
                    $"'{trigger}' is named like the machine's {field} operation, which is never sent as an event."
                )
            );
        return RunAsync(
            field,
            new JsonObject
            {
                ["id"] = id,
                ["input"] = input,
                ["requestId"] = requestId,
                ["clientResult"] = clientResult,
            },
            cancellationToken
        );
    }

    /// <inheritdoc/>
    public async Task<ServerAnswer> GetAsync(
        string id,
        CancellationToken cancellationToken = default
    )
    {
        var answer = await RunAsync("get", new JsonObject { ["id"] = id }, cancellationToken)
            .ConfigureAwait(false);
        return answer.Problem is null && answer.Snapshot is null
            ? ServerAnswer.Refused(RefusalCode.NotFound.ToWire(), "No instance with that id.")
            : answer;
    }

    /// <summary>
    /// Deletes one of the caller's instances. An instance already gone, or never the caller's, is answered discarded too,
    /// so a retry is harmless. Null when it was discarded; otherwise the refusal, or
    /// <see cref="ClientProblemCodes.TransportError"/> when the request failed or its answer could not be read. An answer
    /// that neither says the instance was discarded nor gives a problem does not say it is gone, and is a
    /// <see cref="ClientProblemCodes.TransportError"/> too. Never throws, unless
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public async Task<ServerProblem?> DiscardAsync(
        string id,
        string requestId,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var (answer, refused) = await PostAsync(
                    "discard",
                    new JsonObject { ["id"] = id, ["requestId"] = requestId },
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (refused is not null)
                return refused.Problem;
            if (answer?["problem"] is JsonObject problem)
                return ProblemOf(problem);
            if (
                answer?["discarded"] is JsonValue discarded
                && discarded.TryGetValue(out bool gone)
                && gone
            )
                return null;
            return new ServerProblem(
                ClientProblemCodes.TransportError,
                "The server answered the discard without saying the instance was discarded."
            );
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A request that failed, or an answer that is not one a host wrote (a member given twice among them).
            return new ServerProblem(
                ClientProblemCodes.TransportError,
                string.IsNullOrEmpty(ex.Message) ? "The server could not be reached." : ex.Message
            );
        }
    }

    // One operation, by its persisted id, its values as variables.
    private async Task<ServerAnswer> RunAsync(
        string operation,
        JsonObject values,
        CancellationToken cancellationToken
    )
    {
        var (answer, refused) = await PostAsync(operation, values, cancellationToken)
            .ConfigureAwait(false);
        return refused ?? AnswerOf(answer);
    }

    private async Task<(JsonObject? Answer, ServerAnswer? Refused)> PostAsync(
        string operation,
        JsonObject values,
        CancellationToken cancellationToken
    )
    {
        if (!_documents.TryGetValue(operation, out var document))
            return (
                null,
                ServerAnswer.Refused(
                    ClientOutdated,
                    $"There is no document for '{_shape.Id}.{operation}': the documents are of another version of the machine."
                )
            );

        var variables = new JsonObject();
        foreach (var (name, value) in values)
            if (value is not null && document.Variables.Contains(name))
                variables[name] = value.DeepClone();
        var body = new JsonObject { ["id"] = document.Id, ["variables"] = variables };

        var answered = await TraxHttpTransport
            .PostAsync(
                _options.Http,
                _options.Endpoint,
                body,
                _options.MaxResponseSize,
                _options.RequestTimeout,
                cancellationToken,
                _time
            )
            .ConfigureAwait(false);
        if (answered.Failure is { } failure)
            throw new HttpRequestException(
                failure.Message,
                inner: null,
                failure.Status is { } status ? (System.Net.HttpStatusCode)status : null
            );
        // A GraphQL error with a code is the host's to answer with whatever status it chose.
        if (answered.Errors.Count > 0)
        {
            var error = answered.Errors[0];
            if (
                error.Code is { } code
                && (
                    string.Equals(code, ClientOutdated, StringComparison.Ordinal)
                    || string.Equals(code, ServerOutdated, StringComparison.Ordinal)
                )
            )
                return (null, ServerAnswer.Refused(code, error.Message));
            throw new HttpRequestException(error.Message);
        }

        return (answered.Data?["machines"]?[_field]?[operation] as JsonObject, null);
    }

    private static ServerAnswer AnswerOf(JsonObject? answer)
    {
        if (answer is null)
            return new ServerAnswer();
        try
        {
            var id = Text(answer["id"]);
            if (answer["problem"] is JsonObject problem)
                return new ServerAnswer { Id = id, Problem = ProblemOf(problem) };
            return ServerAnswer.Of(SnapshotOf(answer, push: false), id);
        }
        // A member of the wrong type, or one given twice.
        catch (Exception ex)
            when (ex is FormatException or InvalidOperationException or ArgumentException)
        {
            throw new HttpRequestException(
                $"The server answered a snapshot this client cannot read: {ex.Message}",
                ex
            );
        }
    }

    // The snapshot an answer or a push holds, or a FormatException when it is not one a host wrote: a state that is not
    // a string, a revision that is not a whole number from zero, a context that is not an object, a due time that is
    // not an instant. A push must carry its revision and may carry its row id; an answer may leave the revision out (a
    // store that records none, which is not revision 0: that would order every later answer below it).
    private static ServerSnapshot SnapshotOf(JsonObject node, bool push)
    {
        var state =
            Text(node["state"])
            ?? throw new FormatException("The snapshot has no state, or one that is not a string.");
        if (!RevisionOf(node["revision"], out var revision) || (push && revision is null))
            throw new FormatException("The snapshot's revision is not a whole number from zero.");
        if (!ContextOf(node["context"], out var context))
            throw new FormatException("The snapshot's context is not an object.");
        if (NestsDeeperThan(context, MaxStoredDepth - 1))
            throw new FormatException(
                $"The snapshot's context nests deeper than a stored snapshot may ({MaxStoredDepth} levels, the snapshot counting as one)."
            );
        var rowId = push ? RowIdOf(node["rowId"]) : null;
        return new ServerSnapshot
        {
            RowId = rowId,
            Revision = revision,
            State = state,
            Context = WithoutNulls(context),
            // A due time the server says it cannot know, or does not say at all, is left unknown, so it is never read
            // as "no timer": absent is not null.
            DueAtKnown = Flag(node, "dueAtKnown") && node.ContainsKey("dueAt"),
            DueAt = DueAtOf(node["dueAt"]),
        };
    }

    // A row id is a whole number as Trax.Api writes its Long, kept as its decimal text (2.0 is the 2 a JavaScript host
    // may write). Anything else, a string among them, is not a row id a host wrote.
    private static string? RowIdOf(JsonNode? node)
    {
        if (node is null)
            return null;
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number)
        {
            if (
                value.TryGetValue<long>(out var whole)
                && whole is >= -(long)MaxSafeInteger and <= (long)MaxSafeInteger
            )
                return whole.ToString(CultureInfo.InvariantCulture);
            if (
                value.TryGetValue<double>(out var number)
                && Math.Abs(number) <= MaxSafeInteger
                && Math.Floor(number) == number
            )
                return ((long)number).ToString(CultureInfo.InvariantCulture);
        }
        throw new FormatException("The snapshot's rowId is not a whole number.");
    }

    // The deepest a stored snapshot nests, itself counting as one (conformance/limits.json, maxStoredDepth): no store
    // writes one deeper and no engine reads one.
    private const int MaxStoredDepth = 64;

    // Whether a value nests deeper than `levels` arrays and objects, itself counting as one. Never recurses.
    private static bool NestsDeeperThan(JsonNode? value, int levels)
    {
        var pending = new Stack<(JsonNode? Node, int Depth)>();
        pending.Push((value, 1));
        while (pending.TryPop(out var next))
        {
            var members = next.Node switch
            {
                JsonObject o => o.Select(m => m.Value),
                JsonArray a => a,
                _ => null,
            };
            if (members is null)
                continue;
            if (next.Depth > levels)
                return true;
            foreach (var member in members)
                pending.Push((member, next.Depth + 1));
        }
        return false;
    }

    // A revision is a whole number from zero, or null for a store that records none.
    private static bool RevisionOf(JsonNode? node, out long? revision)
    {
        revision = null;
        if (node is null)
            return true;
        if (node is not JsonValue value)
            return false;
        // Past 2^53 - 1 the TypeScript and Rust clients, which read a number as a double, cannot tell a revision from
        // its neighbours, so no client takes one.
        if (value.TryGetValue<long>(out var whole))
        {
            revision = whole;
            return whole is >= 0 and <= (long)MaxSafeInteger;
        }
        // 2.0 is the whole number a JavaScript host may write for 2.
        if (
            value.TryGetValue<double>(out var number)
            && number >= 0
            && number <= MaxSafeInteger
            && Math.Floor(number) == number
        )
        {
            revision = (long)number;
            return true;
        }
        return false;
    }

    private const double MaxSafeInteger = 9007199254740991;

    // A member that is true, false, or absent (false); anything else is not a snapshot a host wrote.
    private static bool Flag(JsonObject node, string name) =>
        node[name] switch
        {
            null => false,
            JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
            _ => throw new FormatException($"The {name} member is not a boolean."),
        };

    /// <inheritdoc/>
    /// <remarks>
    /// Each push becomes a message: a snapshot (with its incarnation), <see cref="StreamMessage.Gone"/> for a deleted
    /// instance or one the server will not let the caller watch, <see cref="StreamMessage.ClientOutdated"/>, and
    /// <see cref="StreamMessage.Reload"/> when the server asks for one. A socket the host refused (closed with 4401 or
    /// 4403, or an upgrade answered 401 or 403) is <see cref="StreamMessage.Refused"/>, and is not subscribed again; so
    /// is a stream the host refused with a GraphQL error coded <c>TRAX_AUTHORIZATION</c> or <c>AUTH_NOT_AUTHORIZED</c>
    /// (<c>FORBIDDEN</c>) or <c>AUTH_NOT_AUTHENTICATED</c> (<c>UNAUTHENTICATED</c>), one whose error code is among
    /// <see cref="GraphQLMachineServerOptions.TerminalStreamErrors"/> (with that code). A socket that follows no more
    /// subscriptions (a <see cref="SocketUnavailableException"/>: it was disposed), one whose <c>Subscribe</c> throws
    /// when the stream is subscribed again, and a message <paramref name="onMessage"/> threw on end it as
    /// <see cref="StreamMessage.Ended"/>, <see cref="StreamEndReason.Failed"/> and
    /// <see cref="ClientProblemCodes.TransportError"/>. A push the client
    /// cannot take as one a host wrote (not an object, a member of the wrong type or given twice, a revision that is not
    /// a whole number from zero, a due time that is not an instant) is dropped and becomes
    /// <see cref="StreamMessage.Reload"/>, so the instance is read again and the stream goes on. A stream that ends any
    /// other way is subscribed again after the resubscribe delays; the new stream's first event is the instance as it
    /// is then. Past <see cref="GraphQLMachineServerOptions.MaxResubscribeAttempts"/> tries in a row without a
    /// stream delivering a change, gone or a reload, it ends as <see cref="StreamMessage.Ended"/>, <see cref="StreamEndReason.Lost"/> and
    /// <see cref="ClientProblemCodes.StreamLost"/>.
    /// </remarks>
    public IDisposable Subscribe(string id, Action<StreamMessage> onMessage)
    {
        var subscription = new Resubscribing(this, id, onMessage);
        subscription.Open();
        return subscription;
    }

    private sealed class Resubscribing(
        GraphQLMachineServer server,
        string id,
        Action<StreamMessage> onMessage
    ) : IDisposable, ISubscriptionSink
    {
        private readonly Lock _gate = new();
        private bool _wanted = true;
        private int _attempt;

        // Resubscribes since a stream last delivered a change, gone or a reload; past the server's most, the stream is
        // lost. A subscribe going out, or a stream that ends with errors before it delivers, does not count it again.
        private int _tries;

        // The snapshots the current stream delivered. Every stream's first push is the instance as it is, so only a
        // second says the stream held: the resubscribe delays start over then. A reload push is not one.
        private int _pushes;
        private bool _ended;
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
                if (!_wanted)
                    return;
                _ended = false;
                _pushes = 0;
            }
            var current = server._options.Socket.Subscribe(
                new JsonObject
                {
                    ["id"] = server._changed.Id,
                    ["variables"] = new JsonObject { ["id"] = id },
                },
                this
            );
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

        public void Next(JsonObject value)
        {
            StreamMessage? message;
            bool again;
            try
            {
                (message, again) = Read(value);
            }
            catch (Exception)
            {
                // A member of the wrong type, or one given twice: not a push a host wrote. It is dropped, and the
                // instance read again, so the client neither stops nor holds what it cannot check.
                message = new StreamMessage.Reload();
                again = false;
            }
            if (again)
                Again();
            else if (message is not null)
            {
                lock (_gate)
                {
                    // A change, gone or a reload delivered: the stream held, so the drops in a row are counted again
                    // from zero.
                    if (
                        message
                        is StreamMessage.Changed
                            or StreamMessage.Gone
                            or StreamMessage.Reload
                    )
                        _tries = 0;
                    if (message is StreamMessage.Changed && ++_pushes == 2)
                        _attempt = 0;
                }
                Deliver(message);
            }
        }

        // What one push says: a message to deliver, or a stream to subscribe again. Throws on a push it cannot read.
        private (StreamMessage? Message, bool Again) Read(JsonObject value)
        {
            if (value["errors"] is JsonArray { Count: > 0 } errors)
            {
                var ended = EndOf(errors);
                return (ended, ended is null);
            }
            if (value["data"]?[server._pushField] is not JsonObject change)
                throw new FormatException("The push is not an object.");
            switch (change["problem"])
            {
                case JsonObject problem:
                    var code =
                        Text(problem["code"])
                        ?? throw new FormatException("The push's problem has no code.");
                    if (string.Equals(code, ClientOutdated, StringComparison.Ordinal))
                        return (new StreamMessage.ClientOutdated(), false);
                    if (
                        string.Equals(code, RefusalCode.NotFound.ToWire(), StringComparison.Ordinal)
                    )
                        return (new StreamMessage.Gone(NotFound: true), false);
                    return (null, true);
                case null:
                    break;
                default:
                    throw new FormatException("The push's problem is not an object.");
            }
            if (Flag(change, "gone"))
                return (new StreamMessage.Gone(NotFound: false), false);
            if (Flag(change, "reload"))
                return (new StreamMessage.Reload(), false);
            return (new StreamMessage.Changed(SnapshotOf(change, push: true)), false);
        }

        public void Error(Exception error)
        {
            if (RefusedCode(error) is { } code)
                Deliver(new StreamMessage.Refused(code, error.Message));
            // No socket to follow it over: subscribing again gets the same answer.
            else if (error is SocketUnavailableException)
                Deliver(Failed(error.Message));
            else if (error is SubscriptionErrorException { Errors: var errors })
            {
                StreamMessage? ended;
                try
                {
                    ended = EndOf(errors);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    // A member given twice: errors this client cannot read say nothing about why the stream ended, so
                    // it is subscribed again, as after any other error.
                    ended = null;
                }
                if (ended is not null)
                    Deliver(ended);
                else
                    Again();
            }
            else
                Again();
        }

        // How GraphQL errors end the stream for good: CLIENT_OUTDATED, a refusal the host answers per operation, or a
        // code the caller named terminal. Null for any other, which is subscribed again.
        private StreamMessage? EndOf(JsonArray errors)
        {
            if (
                errors.Count == 0
                || errors[0] is not JsonObject first
                || Text((first["extensions"] as JsonObject)?["code"]) is not { } code
            )
                return null;
            if (string.Equals(code, ClientOutdated, StringComparison.Ordinal))
                return new StreamMessage.ClientOutdated();
            var message = Text(first["message"]) is { Length: > 0 } said ? said : code;
            if (RefusedErrors.TryGetValue(code, out var refused))
                return new StreamMessage.Refused(
                    refused,
                    $"The host refused the stream: {message}"
                );
            return server._terminal.Contains(code)
                ? new StreamMessage.Refused(code, message)
                : null;
        }

        // The code a socket the host refused stops the controller with, or null for a close to subscribe again after.
        private static string? RefusedCode(Exception error) =>
            error switch
            {
                SocketClosedException { CloseStatus: 4401 }
                or SocketClosedException { HttpStatus: 401 } =>
                    RefusalCode.Unauthenticated.ToWire(),
                SocketClosedException { CloseStatus: 4403 }
                or SocketClosedException { HttpStatus: 403 } => RefusalCode.Forbidden.ToWire(),
                _ => null,
            };

        public void Complete() => Again();

        private void Deliver(StreamMessage message)
        {
            lock (_gate)
            {
                if (!_wanted || _ended)
                    return;
                if (message.EndReason is not null)
                    _ended = true;
            }
            try
            {
                onMessage(message);
            }
            catch (Exception ex)
            {
                HandlerThrew(ex, message);
            }
        }

        // The handler threw on a message: the stream ends, is not subscribed again, and, unless the message already
        // ended it, ends with that failure, as a TraxClient stream whose handler throws does.
        private void HandlerThrew(Exception thrown, StreamMessage on)
        {
            IDisposable? close;
            lock (_gate)
            {
                if (!_wanted)
                    return;
                _ended = true;
                close = _current;
                _current = null;
            }
            close?.Dispose();
            if (on.EndReason is not null)
                return;
            try
            {
                onMessage(Failed($"The stream's handler threw: {thrown.Message}"));
            }
            catch (Exception)
            {
                // The handler threw on the failure too: the stream has ended either way.
            }
        }

        // A stream with nothing left to follow: it ends as failed, coded TRANSPORT_ERROR.
        private static StreamMessage.Ended Failed(string message) =>
            new(StreamEndReason.Failed, ClientProblemCodes.TransportError, message);

        // The stream ended without a reason: close it and subscribe again after the next delay; or, past the most tries
        // since a stream last delivered, end it as lost.
        private void Again()
        {
            IDisposable? close;
            var tries = 0;
            Wait? wait = null;
            lock (_gate)
            {
                if (!_wanted || _ended)
                    return;
                close = _current;
                _current = null;
                tries = _tries;
                // Past the most, Deliver marks the stream ended when it hands the end over.
                if (server._maxResubscribeAttempts is not { } most || tries < most)
                    wait = NextWait();
            }
            close?.Dispose();
            if (wait is not { } next)
            {
                Deliver(Lost(tries));
                return;
            }
            _ = CancelAndDisposeAsync(next.Previous);
            _ = Task.Delay(next.Delay, server._time, next.Token)
                .ContinueWith(
                    t =>
                    {
                        if (!t.IsCanceled)
                            Reopen(next.Source);
                    },
                    TaskScheduler.Default
                );
        }

        // The wait before subscribing again, its timer's source, its token taken while the source is live, and the
        // source of a delay already pending, which it replaces so the stream is subscribed again once. Under the gate.
        private readonly record struct Wait(
            TimeSpan Delay,
            CancellationTokenSource Source,
            CancellationToken Token,
            CancellationTokenSource? Previous
        );

        private Wait NextWait()
        {
            _ended = true;
            _tries++;
            var delay = Backoff.Delay(server._resubscribeDelays, _attempt, server._random);
            _attempt++;
            var previous = _timer;
            var source = _timer = new CancellationTokenSource();
            return new Wait(delay, source, source.Token, previous);
        }

        private static StreamMessage.Ended Lost(int tries) =>
            new(
                StreamEndReason.Lost,
                ClientProblemCodes.StreamLost,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The stream was lost: it could not be subscribed again after {tries} tries."
                )
            );

        // Subscribes again after a delay. A socket whose Subscribe throws (a custom socket's bug, or one disposed) has
        // no stream to follow: the stream ends as it does on a socket that follows no more subscriptions.
        private void Reopen(CancellationTokenSource fired)
        {
            try
            {
                Open(fired);
            }
            catch (Exception ex)
            {
                Deliver(
                    Failed(
                        $"The stream could not be subscribed again: the socket's Subscribe threw: {ex.Message}"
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

    // A context that is null or left out is empty, and one that is an object is itself; any other is not a context.
    private static bool ContextOf(JsonNode? node, out JsonObject? context)
    {
        context = node as JsonObject;
        return node is null or JsonObject;
    }

    private static ServerProblem ProblemOf(JsonObject problem) =>
        new(Text(problem["code"]) ?? "", Text(problem["message"]) ?? "");

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    // A due time is null, or an instant: a date and a time with its offset. One without an offset names no instant.
    private static DateTimeOffset? DueAtOf(JsonNode? node)
    {
        if (node is null)
            return null;
        if (
            Text(node) is { } text
            && Instant.IsMatch(text)
            && DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var instant
            )
        )
            return instant;
        throw new FormatException("The snapshot's dueAt is not an instant.");
    }

    /// <summary>
    /// The context with every null member left out, at every depth: a typed answer cannot tell a member stored as null
    /// from one the state does not hold, and the server compares a prediction with null and absent equal.
    /// </summary>
    internal static JsonObject WithoutNulls(JsonObject? context)
    {
        var result = new JsonObject();
        if (context is null)
            return result;
        foreach (var (name, value) in context)
            if (value is not null)
                result[name] = Strip(value);
        return result;
    }

    private static JsonNode Strip(JsonNode node) =>
        node switch
        {
            JsonObject o => WithoutNulls(o),
            JsonArray a => new JsonArray(a.Select(v => v is null ? null : Strip(v)).ToArray()),
            _ => node.DeepClone(),
        };

    /// <summary>The machine's field under <c>machines</c>: its kebab-case id in camelCase (<c>topic-map</c> is <c>topicMap</c>).</summary>
    internal static string MachineField(string machineId) =>
        string.Concat(
            machineId
                .Split('-', StringSplitOptions.RemoveEmptyEntries)
                .Select((part, i) => i == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..])
        );

    /// <summary>
    /// An event's field: the trigger in camelCase, as the server names it. The leading run of capitals is lowered, keeping
    /// the last one of a run a lowercase letter follows (<c>ID</c> is <c>id</c>, <c>URLPath</c> is <c>urlPath</c>).
    /// </summary>
    internal static string EventField(string trigger)
    {
        var upper = 0;
        while (upper < trigger.Length && trigger[upper] is >= 'A' and <= 'Z')
            upper++;
        if (upper == 0)
            return trigger;
        if (upper == 1 || upper == trigger.Length)
            return trigger[..upper].ToLowerInvariant() + trigger[upper..];
        return trigger[..(upper - 1)].ToLowerInvariant() + trigger[(upper - 1)..];
    }

    [GeneratedRegex(@"\$(?<name>\w+)\s*:", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DeclaredVariable { get; }

    [GeneratedRegex(
        @"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?(?:Z|[+-][0-9]{2}:[0-9]{2})\z",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Instant { get; }
}
