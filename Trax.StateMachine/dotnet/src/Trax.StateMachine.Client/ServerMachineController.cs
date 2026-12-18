using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Client;

/// <summary>
/// Drives one instance of a machine a server owns. The server applies every transition; the client only predicts.
/// </summary>
/// <remarks>
/// <para><b>Events</b> are sent one at a time, each under its own request id, in the order they were sent. While one is
/// pending the view shows the prediction, which is sent beside it; the server's answer replaces it, and a refusal or a
/// transport failure goes back to what the server confirmed. An event the predictor refuses is still sent, without a
/// prediction. An event bound to the machine's effect is sent with no prediction, and nothing after it is predicted
/// until it answers; so is an event with an edge that rests on a custom rule the predictor holds no handler for (a
/// predictor built from the IR holds none).</para>
/// <para><b>Ordering.</b> Every snapshot, pushed or answered, carries its revision, and one at or below the revision held
/// is dropped. An answer without one (a store that records none) is taken and cannot be ordered: the next snapshot, with a
/// revision or without, is taken after it. The instance is read again only after a reload push, a new incarnation or a
/// <c>CLIENT_DIVERGENCE</c>.</para>
/// <para><b>Retries.</b> <c>SERVER_OUTDATED</c> is retried under the same request id after each of the retry delays. A
/// transport failure ends the event as failed; <see cref="RetryAsync"/> resends it under the same request id, so the
/// server replays it rather than applying it twice.</para>
/// <para><b>Syncing.</b> <see cref="SyncToAsync"/> brings the server to where a page that ran ahead of it is. It plans
/// from what the server confirmed once every earlier event has settled, sends the first event of the plan, and plans
/// again from each answer. A refusal reads the instance once and plans again; a later sync supersedes it.</para>
/// <para><b>Stopping.</b> A gone instance and <c>CLIENT_OUTDATED</c> stop the controller for good.</para>
/// <para><b>Threads.</b> The controller does its work on one exclusive scheduler, so it handles one thing at a time
/// whichever thread calls it. <see cref="Changed"/> is raised there: a handler reads <see cref="View"/> and must not
/// block on the controller. A UI app marshals to its own thread from the handler. A handler that throws is reported to
/// <see cref="Trace"/> and does not stop the controller or the handlers after it.</para>
/// <para>Every operation is total: none throws for a refusal or a failed request.</para>
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/dotnet-client">SDK reference</seealso>
public sealed class ServerMachineController : IDisposable
{
    /// <summary>The default delays between retries of a <c>SERVER_OUTDATED</c> answer or a failed read.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultRetryDelays =
    [
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
    ];

    private static readonly string ClientOutdated = RefusalCode.ClientOutdated.ToWire();
    private static readonly string ServerOutdated = RefusalCode.ServerOutdated.ToWire();
    private static readonly string ClientDivergence = RefusalCode.ClientDivergence.ToWire();
    private static readonly string NotFound = RefusalCode.NotFound.ToWire();

    // The refusals a sync reads the instance again after, once: what the server holds is not what the plan was made from.
    private static readonly HashSet<string> Replans = new(StringComparer.Ordinal)
    {
        RefusalCode.GuardFailed.ToWire(),
        RefusalCode.NoTransition.ToWire(),
        RefusalCode.ClientDivergence.ToWire(),
        RefusalCode.Conflict.ToWire(),
    };

    // Every await in this class is ConfigureAwait(true): work posted to the loop must resume on it, and
    // ConfigureAwait(false) would resume on the thread pool, beside whatever the loop runs next.
    private readonly TimeProvider _time;

    private readonly TaskScheduler _loop =
        new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
    private readonly MachineShape _shape;
    private readonly IMachineServer _server;
    private readonly IMachinePredictor? _predictor;
    private readonly JsonNode? _startInput;
    private readonly Func<string> _newRequestId;
    private readonly IReadOnlyList<TimeSpan> _retryDelays;
    private readonly Lock _startGate = new();
    private readonly JsonObject _ir;
    private IrMachine? _planner;

    private string? _id;
    private string? _startRequestId;
    private MachineStatus _status = MachineStatus.Loading;
    private Snapshot? _confirmed;
    private string? _rowId;
    private long? _revision;
    private DateTimeOffset? _dueAt;
    private MachineProblem? _problem;
    private MachineError? _error;

    private readonly List<QueuedEvent> _queue = [];
    private bool _sending;
    private EventRequest? _lastFailed;
    private bool _startFailed;

    // An instance opened by id whose first read failed past every retry: RetryAsync reads it again.
    private bool _readFailed;

    // While the start or the first read, or a retried start, is in flight: a send waits for it rather than failing.
    private bool _opening;

    // Once a start or a first read has begun. A send before it waits for StartAsync, as one during it does.
    private bool _opened;
    private readonly List<TaskCompletionSource<SendOutcome>> _startWaiters = [];

    private bool _disposed;
    private Task? _started;

    // Settles StartAsync's task once the start or the first read has, or once the controller is disposed while either is
    // in flight.
    private readonly TaskCompletionSource _startSettled = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    // Cancelled on dispose: every request still in flight is let go, and the host hears nothing more. The token is taken
    // when the controller is built, so it can still be read, cancelled, once the source is disposed.
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _alive;
    private IDisposable? _stream;
    private CancellationTokenSource _timers = new();

    private bool _reloading;
    private string? _reloadRowId;

    // Set by a CLIENT_DIVERGENCE: nothing more is sent, predicted from the snapshot that diverged, until the instance
    // has been read again.
    private bool _resyncing;
    private bool _reloadAgain;

    // The incarnation the read after this one asks for: one a push named while a read for another was pending.
    private string? _reloadNextRowId;
    private ServerSnapshot? _buffered;

    // The sync that runs is the one of this generation; an older one settles superseded at its next step.
    private long _syncGeneration;
    private bool _unsaved;
    private List<TaskCompletionSource> _syncWaiters = [];

    private MachineView _view;

    /// <summary>Builds a controller. It sends nothing until <see cref="StartAsync"/>.</summary>
    /// <exception cref="ArgumentException">The predictor is of another version of the machine than the manifest.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// One of <see cref="ServerMachineOptions.RetryDelays"/> is below zero or longer than <see cref="int.MaxValue"/>
    /// milliseconds.
    /// </exception>
    public ServerMachineController(ServerMachineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Trax.Client.TraxHttpTransport.RequireDelays(
            options.RetryDelays,
            "retry delay",
            nameof(options)
        );
        _shape = MachineShape.Of(options.Machine);
        _ir = options.Machine.Ir;
        _server = options.Server;
        _predictor = options.Predictor;
        if (
            _predictor is not null
            && !string.Equals(_predictor.IrHash, options.Machine.IrHash, StringComparison.Ordinal)
        )
            throw new ArgumentException(
                $"The predictor's machine '{_shape.Id}' (IR {_predictor.IrHash}) is another version than the manifest's "
                    + $"(IR {options.Machine.IrHash}). Export the manifest again from a host that runs this version.",
                nameof(options)
            );
        _id = options.Id;
        _startInput = options.StartInput;
        _startRequestId = options.StartRequestId;
        _newRequestId = options.NewRequestId ?? (() => Guid.NewGuid().ToString());
        _retryDelays = options.RetryDelays ?? DefaultRetryDelays;
        _time = options.Time ?? TimeProvider.System;
        _alive = _lifetime.Token;
        _view = BuildView();
    }

    /// <summary>
    /// Raised after every change of <see cref="View"/>, on the controller's scheduler, once the sends the change settled
    /// are settled. A handler that throws is reported to <see cref="Trace"/>; the other handlers still run.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The current view. The same object until something changes.</summary>
    public MachineView View => Volatile.Read(ref _view);

    /// <summary>
    /// Opens the instance: subscribes first, then reads it, so no write falls between the two. Without an id it starts
    /// one under the start request id and subscribes to the id the server minted. The task completes once the start or
    /// the first read has settled, its retries included. Calling it again returns the same task; a start that failed is
    /// resent by <see cref="RetryAsync"/>.
    /// </summary>
    public Task StartAsync()
    {
        lock (_startGate)
        {
            if (_started is null)
            {
                _started = _startSettled.Task;
                _ = Post(OpenAsync)
                    .ContinueWith(
                        opened =>
                        {
                            if (opened.Exception is { } failed)
                                _startSettled.TrySetException(failed.InnerExceptions);
                            else
                                _startSettled.TrySetResult();
                        },
                        TaskScheduler.Default
                    );
            }
            return _started;
        }
    }

    /// <summary>Sends one event under a fresh request id, after every earlier event of this instance has settled.</summary>
    /// <remarks>
    /// A trigger the machine does not declare as an event is refused at once and sent nowhere, with the code the engine's
    /// advance refuses it with: <c>OUTCOME_BOUND</c> for an invoked train's outcome, <c>TIMER_BOUND</c> for a state's
    /// timer, <c>NO_TRANSITION</c> for any other. A send made before <see cref="StartAsync"/>, or while the start or the
    /// first read is in flight, waits for it. Once a start or a first read has ended without an instance (refused, or
    /// given up), a send fails <see cref="ClientProblemCodes.NotReady"/>, and so does one waiting for it. An input nested
    /// deeper than any value may (512 arrays and objects) is refused at once with <c>INVALID_INPUT</c>, and sent nowhere.
    /// </remarks>
    /// <param name="trigger">The trigger's name, as the machine declares it (<c>Coin</c>).</param>
    /// <param name="input">The trigger's input, or null when it takes none.</param>
    public Task<SendOutcome> SendAsync(string trigger, JsonNode? input = null)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        return Post(() =>
        {
            if (_error is not null)
                return Task.FromResult<SendOutcome>(new SendOutcome.Stopped(_error));
            if (_disposed)
                return Task.FromResult(DisposedOutcome());
            // Only an event the machine declares is sent; anything else is refused here, as the engine refuses it.
            if (_shape.Undeclared(trigger) is (var code, var message))
            {
                _problem = Refusal(code.ToWire(), message);
                Emit();
                return Task.FromResult<SendOutcome>(new SendOutcome.Refused(_problem));
            }
            // No host reads a value nested deeper than any value may, and no engine predicts with one.
            if (EventPlanner.NestsTooDeep(input))
            {
                _problem = Refusal(
                    RefusalCode.InvalidInput.ToWire(),
                    $"The input nests deeper than {EventPlanner.MaxNesting} arrays and objects."
                );
                Emit();
                return Task.FromResult<SendOutcome>(new SendOutcome.Refused(_problem));
            }
            if (Unready())
                return Task.FromResult<SendOutcome>(new SendOutcome.Failed(NotReadyProblem()));
            return Enqueue(new QueuedEvent(trigger, input?.DeepClone()));
        });
    }

    /// <summary>
    /// Resends what last failed under the same request id, so the server replays its recorded result if the first
    /// attempt did arrive: the start while there is no instance; for an instance opened by id, a first read that failed
    /// past every retry, which reads it again and settles confirmed with what it read; else the last event that
    /// failed, unless a later event
    /// has been confirmed since, or is queued or in flight now (resending it then would apply it out of order, predicted
    /// from a state the server has moved past): either answers <c>NOTHING_TO_RETRY</c>.
    /// </summary>
    public Task<SendOutcome> RetryAsync() =>
        Post(() =>
        {
            if (_error is not null)
                return Task.FromResult<SendOutcome>(new SendOutcome.Stopped(_error));
            if (_disposed)
                return Task.FromResult(DisposedOutcome());
            if (_startFailed && _id is null)
            {
                if (_startRequestId is null && !TryMint(out _startRequestId, out var unminted))
                    return Task.FromResult<SendOutcome>(new SendOutcome.Failed(unminted));
                _startFailed = false;
                var waiter = NewOutcome();
                _startWaiters.Add(waiter);
                var requestId = _startRequestId.NotNull();
                _ = OpeningAsync(() => CreateAsync(requestId, 0));
                return waiter.Task;
            }
            if (_readFailed && _id is not null && _confirmed is null && !_opening && !_reloading)
            {
                _readFailed = false;
                var waiter = NewOutcome();
                _startWaiters.Add(waiter);
                _ = OpeningAsync(() => ReadAsync(rowId: null));
                return waiter.Task;
            }
            var request = _lastFailed;
            if (request is null)
                return Task.FromResult<SendOutcome>(
                    new SendOutcome.Failed(
                        Refusal(
                            ClientProblemCodes.NothingToRetry,
                            "No event has failed since the last one was retried."
                        )
                    )
                );
            // Every event in the queue was sent after the one that failed; it would go out behind them.
            if (_queue.Count > 0)
                return Task.FromResult<SendOutcome>(
                    new SendOutcome.Failed(
                        Refusal(
                            ClientProblemCodes.NothingToRetry,
                            "A later event is still being sent; the failed one cannot be resent after it."
                        )
                    )
                );
            _lastFailed = null;
            return Enqueue(new QueuedEvent(request.Trigger, request.Input) { Request = request });
        });

    /// <summary>
    /// Brings the server to where a page that ran ahead of it is: the state <paramref name="target"/>, with the fields
    /// event <paramref name="fields"/> applied, moving through <paramref name="navigation"/>. Once every earlier event has
    /// settled it plans from what the server confirmed (<see cref="IMachinePredictor.Plan"/>, or the machine built from
    /// the manifest's IR without a predictor), sends the plan's first event as <see cref="SendAsync"/> does, and plans
    /// again from each answer until the plan is empty. An undetermined plan sends its events, then its trigger with no
    /// prediction.
    /// </summary>
    /// <remarks>
    /// A <c>GUARD_FAILED</c>, <c>NO_TRANSITION</c>, <c>CLIENT_DIVERGENCE</c> or <c>CONFLICT</c> reads the instance once
    /// and plans again; a second settles the sync <see cref="SyncOutcome.Refused"/>. A sync started while another runs
    /// supersedes it: the older settles <see cref="SyncOutcome.Superseded"/> once the event it has in flight answers,
    /// and sends nothing more. No sync sends more than twice the machine's states in events. <see cref="MachineView.Unsaved"/>
    /// holds while a sync runs and after one that did not settle <see cref="SyncOutcome.Synced"/>.
    /// </remarks>
    /// <param name="target">The state the page is in.</param>
    /// <param name="fields">The event that writes the page's fields, with its input, or null when there is none.</param>
    /// <param name="navigation">The triggers, without input, that move between states.</param>
    public Task<SyncOutcome> SyncToAsync(
        string target,
        PlannedEvent? fields,
        IReadOnlyList<string> navigation
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(navigation);
        var request = new SyncRequest(
            target,
            fields is null ? null : fields with { Input = fields.Input?.DeepClone() },
            navigation.ToList()
        );
        return Post(() =>
        {
            if (_error is not null)
                return Task.FromResult<SyncOutcome>(new SyncOutcome.Stopped(_error));
            if (_disposed)
                return Task.FromResult<SyncOutcome>(new SyncOutcome.Failed(DisposedProblem()));
            var generation = ++_syncGeneration;
            _unsaved = true;
            // An older sync waiting for its turn hears of this one now.
            WakeSyncs();
            Emit();
            return SyncAsync(generation, request);
        });
    }

    /// <summary>Whether the predictor allows <paramref name="trigger"/> from what is shown. False before the first snapshot and once stopped.</summary>
    /// <remarks>
    /// Without a predictor, true for any trigger with an edge out of the shown state: the server decides. An event bound to
    /// the effect is judged by its edge alone, since its guard reads an input only the server's effect has, and so is one
    /// whose edge rests on a custom rule the predictor holds no handler for.
    /// </remarks>
    public bool CanSend(string trigger, JsonNode? input = null)
    {
        var view = View;
        if (view.Snapshot is not { } shown || view.Status == MachineStatus.Stopped)
            return false;
        if (Clocked(shown.State, trigger) is { } clocked)
            return clocked.CanFire(shown, trigger, input, Now());
        if (!Predicts(shown.State, trigger))
            return Available(shown).Contains(trigger, StringComparer.Ordinal);
        return _predictor.CanFire(shown, trigger, input);
    }

    /// <summary>The triggers with an edge out of what is shown; none before the first snapshot or once stopped.</summary>
    public IReadOnlyList<string> AvailableTriggers()
    {
        var view = View;
        if (view.Snapshot is not { } shown || view.Status == MachineStatus.Stopped)
            return [];
        return Available(shown);
    }

    private IReadOnlyList<string> Available(Snapshot shown) =>
        _predictor?.AvailableTriggers(shown)
        ?? _shape.TriggersFrom.GetValueOrDefault(shown.State)
        ?? [];

    /// <summary>
    /// Closes the stream, lets go of every request in flight and drops every late answer. Pending sends settle as failed
    /// with <see cref="ClientProblemCodes.Disposed"/>, and a <see cref="StartAsync"/> still waiting completes.
    /// </summary>
    public void Dispose() => _ = Post(DisposeCore);

    // ── The scheduler ──────────────────────────────────────────────────────────────────────────

    // Runs work on the exclusive scheduler. An await inside it resumes there too, so the controller's state is only ever
    // touched by one piece of work at a time, as on a JavaScript event loop.
    private Task Post(Func<Task> work) =>
        Task
            .Factory.StartNew(
                work,
                CancellationToken.None,
                TaskCreationOptions.DenyChildAttach,
                _loop
            )
            .Unwrap();

    private Task<T> Post<T>(Func<Task<T>> work) =>
        Task
            .Factory.StartNew(
                work,
                CancellationToken.None,
                TaskCreationOptions.DenyChildAttach,
                _loop
            )
            .Unwrap();

    private Task Post(Action work) =>
        Task.Factory.StartNew(
            work,
            CancellationToken.None,
            TaskCreationOptions.DenyChildAttach,
            _loop
        );

    private static TaskCompletionSource<SendOutcome> NewOutcome() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void DisposeCore()
    {
        if (_disposed)
            return;
        _disposed = true;
        Close();
        _ = CancelAndDisposeAsync(_timers);
        _ = CancelAndDisposeAsync(_lifetime);
        var queued = _queue.ToList();
        _queue.Clear();
        foreach (var entry in queued)
            entry.Settle.TrySetResult(DisposedOutcome());
        SettleStart(DisposedOutcome());
        _startSettled.TrySetResult();
        WakeSyncs();
        Changed = null;
    }

    // ── Opening ────────────────────────────────────────────────────────────────────────────────

    private Task OpenAsync()
    {
        if (_disposed || _error is not null)
            return Task.CompletedTask;
        if (_id is not null)
        {
            var id = _id;
            return OpeningAsync(() =>
            {
                Listen(id);
                return ReadAsync(rowId: null);
            });
        }
        if (_startRequestId is null && !TryMint(out _startRequestId, out _))
        {
            // Nothing was sent: the start has failed, and RetryAsync mints again.
            _opened = true;
            _startFailed = true;
            Emit();
            FailUnready();
            return Task.CompletedTask;
        }
        var requestId = _startRequestId.NotNull();
        return OpeningAsync(() => CreateAsync(requestId, 0));
    }

    // Mints a request id. A minter that throws is the app's bug: what it was minting for fails INVALID_REQUEST_ID,
    // shown as the problem, and nothing is sent for it.
    private bool TryMint(
        [NotNullWhen(true)] out string? requestId,
        [NotNullWhen(false)] out MachineProblem? problem
    )
    {
        try
        {
            requestId = _newRequestId();
            problem = null;
            return true;
        }
        catch (Exception ex)
        {
            requestId = null;
            problem = _problem = Refusal(
                RefusalCode.InvalidRequestId.ToWire(),
                $"The request id minter threw: {ex.Message}"
            );
            return false;
        }
    }

    // Runs a start or a first read. A send meanwhile waits for it; once it has settled with no snapshot, every send
    // waiting fails NOT_READY.
    private async Task OpeningAsync(Func<Task> open)
    {
        _opening = true;
        _opened = true;
        try
        {
            await open().ConfigureAwait(true);
        }
        finally
        {
            _opening = false;
            FailUnready();
        }
    }

    // Whether there is no instance to send to and none is coming: a start or a first read has ended with no snapshot,
    // and no other is in flight. Before StartAsync one is still coming.
    private bool Unready() => _opened && _confirmed is null && !_opening && !_reloading;

    // Fails every send waiting for an instance that is not coming, and wakes every sync waiting for one.
    private void FailUnready()
    {
        if (_disposed || _error is not null || !Unready())
            return;
        var queued = _queue.ToList();
        _queue.Clear();
        Publish();
        foreach (var entry in queued)
            entry.Settle.TrySetResult(new SendOutcome.Failed(NotReadyProblem()));
        WakeSyncs();
        if (queued.Count > 0)
            Emit();
    }

    private async Task CreateAsync(string requestId, int attempt)
    {
        if (_disposed || _error is not null)
            return;
        ServerAnswer answer;
        try
        {
            answer = Answered(
                await _server
                    .StartAsync(_startInput?.DeepClone(), requestId, _alive)
                    .ConfigureAwait(true)
            );
        }
        catch (Exception ex)
        {
            if (_disposed)
                return;
            FailStart(ex);
            return;
        }
        if (_disposed)
            return;
        if (answer.Problem is { } problem)
        {
            if (
                string.Equals(problem.Code, ServerOutdated, StringComparison.Ordinal)
                && attempt < _retryDelays.Count
            )
            {
                // Another node of a rolling deploy answered: another may run this version. The start settles once the
                // retry has.
                await Later(
                        attempt,
                        () => CreateAsync(requestId, attempt + 1),
                        () => Task.CompletedTask
                    )
                    .ConfigureAwait(true);
                return;
            }
            RefuseStart(problem);
            return;
        }
        if (answer.Id is not { } id)
        {
            FailStart(
                new InvalidOperationException(
                    "The server started an instance without answering its id."
                )
            );
            return;
        }
        Started(id, answer);
    }

    private void FailStart(Exception ex)
    {
        _problem = TransportFailure(ex);
        _startFailed = true;
        Emit();
        SettleStart(new SendOutcome.Failed(_problem));
    }

    private void RefuseStart(ServerProblem problem)
    {
        if (string.Equals(problem.Code, ClientOutdated, StringComparison.Ordinal))
        {
            Stop(new MachineError(ClientOutdated, problem.Message));
            return;
        }
        _problem = Refusal(problem.Code, problem.Message);
        var retryable = string.Equals(problem.Code, ServerOutdated, StringComparison.Ordinal);
        _startFailed = retryable;
        Emit();
        SettleStart(
            retryable ? new SendOutcome.Failed(_problem) : new SendOutcome.Refused(_problem)
        );
    }

    private void Started(string id, ServerAnswer answer)
    {
        _id = id;
        _problem = null;
        Listen(id);
        // The stream's first event is the instance as it is then, so a write between the answer and the subscription
        // reaches it there; the answer is the snapshot to show until then.
        Accept(answer.Snapshot.NotNull(), Source.Answer, out var unreadable);
        // A snapshot this client's machine cannot read stopped the controller, and settled the start with it.
        if (_error is not null)
            return;
        if (unreadable is not null)
        {
            _problem = unreadable;
            Emit();
            SettleStart(new SendOutcome.Failed(unreadable));
            return;
        }
        Emit();
        SettleStart(new SendOutcome.Confirmed(answer.Snapshot.NotNull()));
        Pump();
    }

    private void SettleStart(SendOutcome outcome)
    {
        var waiters = _startWaiters.ToList();
        _startWaiters.Clear();
        foreach (var waiter in waiters)
            waiter.TrySetResult(outcome);
    }

    private void Listen(string id)
    {
        var open = true;
        IDisposable stream;
        try
        {
            stream = _server.Subscribe(
                id,
                message =>
                {
                    _ = Post(() =>
                    {
                        if (open && !_disposed && _error is null)
                            OnStream(message);
                    });
                }
            );
        }
        catch (Exception ex)
        {
            // A server whose Subscribe throws (a custom server's bug) has no stream to follow: the controller stops as
            // it does on a stream the host refused, once whatever opened it has run.
            _ = Post(() =>
            {
                if (!_disposed && _error is null)
                    OnStream(
                        new StreamMessage.Ended(
                            StreamEndReason.Failed,
                            ClientProblemCodes.TransportError,
                            $"The change stream could not be opened: the server's Subscribe threw: {ex.Message}"
                        )
                    );
            });
            return;
        }
        _stream = new Closer(() =>
        {
            if (!open)
                return;
            open = false;
            stream.Dispose();
        });
    }

    private void Close()
    {
        var stream = _stream;
        _stream = null;
        stream?.Dispose();
    }

    private void OnStream(StreamMessage message)
    {
        switch (message)
        {
            case StreamMessage.Changed changed:
                var taken = Accept(changed.Snapshot, Source.Push, out var unreadable);
                if (unreadable is not null)
                {
                    // Not a snapshot this client can hold: the push is dropped and the instance read again.
                    Reload(rowId: null);
                    return;
                }
                if (taken)
                    Emit();
                Pump();
                return;
            case StreamMessage.Gone gone:
                Stop(
                    gone.NotFound
                        ? new MachineError(
                            ClientProblemCodes.Gone,
                            "The server holds no such instance for this caller.",
                            Deleted: false
                        )
                        : new MachineError(
                            ClientProblemCodes.Gone,
                            "The instance was deleted or expired.",
                            Deleted: true
                        )
                );
                return;
            case StreamMessage.ClientOutdated:
                Stop(
                    new MachineError(
                        ClientOutdated,
                        "The server no longer serves this version of the machine. Reload."
                    )
                );
                return;
            case StreamMessage.Refused refused:
                Stop(new MachineError(refused.Code, refused.Message));
                return;
            case StreamMessage.Ended ended:
                Stop(new MachineError(ended.Code, ended.Message));
                return;
            default:
                // A reload, or a message this version does not know: read the instance again.
                Reload(rowId: null);
                return;
        }
    }

    // ── Reading ────────────────────────────────────────────────────────────────────────────────

    private void Reload(string? rowId)
    {
        if (_reloading)
        {
            _reloadAgain = true;
            if (rowId is not null)
                _reloadNextRowId = rowId;
            return;
        }
        _reloadRowId = rowId;
        _ = ReadAsync(rowId);
    }

    private async Task ReadAsync(string? rowId, int attempt = 0)
    {
        if (_disposed || _error is not null || _id is null)
            return;
        _reloading = true;
        _reloadRowId = rowId;
        var id = _id;
        ServerAnswer answer;
        try
        {
            answer = Answered(await _server.GetAsync(id, _alive).ConfigureAwait(true));
        }
        catch (Exception ex)
        {
            if (_disposed || _error is not null)
                return;
            await ReadFailedAsync(rowId, attempt, TransportFailure(ex)).ConfigureAwait(true);
            return;
        }
        if (_disposed || _error is not null)
            return;

        if (answer.Problem is { } problem)
        {
            if (
                string.Equals(problem.Code, ServerOutdated, StringComparison.Ordinal)
                && attempt < _retryDelays.Count
            )
            {
                await Later(
                        attempt,
                        () => ReadAsync(rowId, attempt + 1),
                        () =>
                        {
                            EndRead();
                            Pump();
                            return Task.CompletedTask;
                        }
                    )
                    .ConfigureAwait(true);
                return;
            }
            ReadRefused(problem);
            return;
        }
        var snapshot = answer.Snapshot.NotNull() with
        {
            RowId = answer.Snapshot.RowId ?? rowId ?? _rowId,
        };
        var unopened = _confirmed is null;
        var changed = Accept(snapshot, Source.Load, out var unreadable);
        if (unreadable is not null)
        {
            await ReadFailedAsync(rowId, attempt, unreadable).ConfigureAwait(true);
            return;
        }
        FinishRead(rowId, changed, unopened);
    }

    private void ReadRefused(ServerProblem problem)
    {
        var first = _confirmed is null;
        EndRead();
        if (string.Equals(problem.Code, ClientOutdated, StringComparison.Ordinal))
            Stop(new MachineError(ClientOutdated, problem.Message));
        else if (string.Equals(problem.Code, NotFound, StringComparison.Ordinal))
            Stop(new MachineError(ClientProblemCodes.Gone, problem.Message, Deleted: false));
        else
        {
            _problem = Refusal(problem.Code, problem.Message);
            // A first read another version kept answering failed past every retry; any other refusal is the
            // host's answer, and reading again would get it again.
            var failed = string.Equals(problem.Code, ServerOutdated, StringComparison.Ordinal);
            _readFailed = first && failed;
            Emit();
            // A push may have opened the instance meanwhile: whoever waits for the start has it.
            SettleStart(
                !first ? new SendOutcome.Confirmed(ConfirmedSnapshot())
                : failed ? new SendOutcome.Failed(_problem)
                : new SendOutcome.Refused(_problem)
            );
            Pump();
        }
    }

    private void FinishRead(string? rowId, bool changed, bool unopened)
    {
        // A push of the incarnation now held is taken after the read; one of another incarnation is kept until a read
        // of that incarnation answers.
        var buffered = _buffered;
        var dropped = false;
        if (
            buffered is not null
            && _error is null
            && string.Equals(buffered.RowId, _rowId, StringComparison.Ordinal)
        )
        {
            _buffered = null;
            changed = Accept(buffered, Source.Push, out var unreadablePush) || changed;
            dropped = unreadablePush is not null;
        }
        EndRead();
        // A kept push this client cannot hold is dropped, as one that came now would be, and the instance read again.
        if (dropped && !_disposed && _error is null)
            Reload(rowId: null);
        if (_error is not null)
            return;
        // The first snapshot ends whatever failure the reads before it showed.
        if (unopened && _confirmed is not null && _problem is not null)
        {
            _problem = null;
            changed = true;
        }
        // A first read RetryAsync resent settles with what it read.
        if (_startWaiters.Count > 0 && _confirmed is not null)
        {
            _problem = null;
            changed = true;
            SettleStart(new SendOutcome.Confirmed(ConfirmedSnapshot()));
        }
        if (changed)
            Emit();
        Pump();
    }

    // A read that did not get through, or whose answer this client cannot hold, is read again after the next delay; past
    // the last, the read ends with the failure shown. The first read settles the start once its retries have.
    private async Task ReadFailedAsync(string? rowId, int attempt, MachineProblem failure)
    {
        _problem = failure;
        Emit();
        await Later(
                attempt,
                () => ReadAsync(rowId, attempt + 1),
                () =>
                {
                    var first = _confirmed is null;
                    EndRead();
                    if (!_disposed && _error is null)
                    {
                        // A first read that failed past every retry is RetryAsync's to read again. One a push opened the
                        // instance during settles whoever waits for the start with it.
                        if (first)
                        {
                            _readFailed = true;
                            SettleStart(new SendOutcome.Failed(failure));
                        }
                        else
                            SettleStart(new SendOutcome.Confirmed(ConfirmedSnapshot()));
                    }
                    Pump();
                    return Task.CompletedTask;
                }
            )
            .ConfigureAwait(true);
    }

    private void EndRead()
    {
        _reloading = false;
        _reloadRowId = null;
        if (_reloadAgain && !_disposed && _error is null)
        {
            _reloadAgain = false;
            var next = _reloadNextRowId;
            _reloadNextRowId = null;
            Reload(next);
            return;
        }
        _resyncing = false;
        WakeSyncs();
        FailUnready();
    }

    // ── Ordering ───────────────────────────────────────────────────────────────────────────────

    private enum Source
    {
        Push,
        Answer,
        Load,
    }

    // Whether a snapshot at `incoming` is at or below one at `held`. A missing revision on either side cannot be ordered,
    // so it is never older.
    private static bool OlderOrSame(long? incoming, long? held) =>
        incoming is { } i && held is { } h && i <= h;

    // Takes a server snapshot if it is newer than the one held; returns whether the view changed. A push of another
    // incarnation than the one held starts one read instead, and is kept until that read answers. A snapshot this
    // client cannot write as canonical wire (a number past a double's range, which no engine stores) is not taken:
    // `unreadable` says why, and whatever carried it is a failure.
    private bool Accept(ServerSnapshot incoming, Source source, out MachineProblem? unreadable)
    {
        unreadable = null;
        var rowId = incoming.RowId;
        var otherIncarnation =
            rowId is not null
            && _rowId is not null
            && !string.Equals(rowId, _rowId, StringComparison.Ordinal);

        if (otherIncarnation && source != Source.Load)
        {
            BufferOtherIncarnation(incoming, rowId);
            return false;
        }
        if (!otherIncarnation && OlderOrSame(incoming.Revision, _revision))
        {
            // A read of the revision held, asked for because an answer did not know the due time of its timed state,
            // brings the due time and nothing else.
            if (
                source == Source.Load
                && incoming.Revision == _revision
                && _dueAt is null
                && incoming.DueAtKnown
                && incoming.DueAt is not null
                && string.Equals(_confirmed?.State, incoming.State, StringComparison.Ordinal)
            )
            {
                _dueAt = incoming.DueAt;
                return true;
            }
            return false;
        }

        var snapshot = new Snapshot
        {
            Machine = _shape.Id,
            Version = _shape.Version,
            State = incoming.State,
            Context = (JsonObject)incoming.Context.DeepClone(),
        };
        if (_predictor is not null)
        {
            if (Rehydrated(_predictor, snapshot, out unreadable) is not { } rehydrated)
                return false;
            snapshot = rehydrated;
        }

        TakeDueAt(incoming, snapshot, source, otherIncarnation);
        _confirmed = snapshot;
        _rowId = rowId ?? _rowId;
        _revision = incoming.Revision;
        if (_status == MachineStatus.Loading)
            _status = MachineStatus.Ready;
        return true;
    }

    private void BufferOtherIncarnation(ServerSnapshot incoming, string? rowId)
    {
        // The row was deleted and created again: its revisions restart, so they say nothing against the ones held.
        // A read already pending answers without saying which incarnation it read, so unless it asked for this one,
        // another read asks for it after.
        if (!_reloading || !string.Equals(_reloadRowId, rowId, StringComparison.Ordinal))
            Reload(rowId);
        if (
            _buffered is null
            || !string.Equals(_buffered.RowId, rowId, StringComparison.Ordinal)
            || !OlderOrSame(incoming.Revision, _buffered.Revision)
        )
            _buffered = incoming;
    }

    // The snapshot as this client's machine reads it, or null when it cannot: `unreadable` says why when this client
    // cannot write it, and a snapshot of another version stops the controller.
    private Snapshot? Rehydrated(
        IMachinePredictor predictor,
        Snapshot snapshot,
        out MachineProblem? unreadable
    )
    {
        unreadable = null;
        RehydrationResult parsed;
        try
        {
            parsed = predictor.Rehydrate(predictor.Serialize(snapshot));
        }
        catch (Exception ex)
        {
            unreadable = new MachineProblem(
                MachineProblemKind.Transport,
                ClientProblemCodes.TransportError,
                $"The server sent a snapshot this client cannot hold: {ex.Message}"
            );
            return null;
        }
        if (parsed is not RehydrationResult.Ok ok)
        {
            // The server serves a snapshot this client's machine cannot read: it was built for another version.
            var error = (RehydrationResult.Error)parsed;
            Stop(
                new MachineError(
                    ClientOutdated,
                    $"The server's snapshot is not one this client's machine can read ({error.Code.ToWire()}): {error.Message}"
                )
            );
            return null;
        }
        return ok.Snapshot;
    }

    private void TakeDueAt(
        ServerSnapshot incoming,
        Snapshot snapshot,
        Source source,
        bool otherIncarnation
    )
    {
        // The due time is the server's: a known one replaces the one held, null included. An answer that does not know
        // it keeps the one held only while the instance stays in the state it was given for; in any other state a timed
        // state is read once for it.
        var sameState =
            !otherIncarnation
            && _confirmed is not null
            && string.Equals(_confirmed.State, snapshot.State, StringComparison.Ordinal);
        var timed = _shape.TimedStates.Contains(snapshot.State);
        if (incoming.DueAtKnown)
            _dueAt = incoming.DueAt;
        else if (sameState && _dueAt is not null)
        {
            // Kept: the same state, and the answer does not know better.
        }
        else
        {
            _dueAt = null;
            if (timed && source != Source.Load)
                Reload(rowId: null);
        }
    }

    // ── Sending ────────────────────────────────────────────────────────────────────────────────

    private sealed record EventRequest(
        string Id,
        string Trigger,
        JsonNode? Input,
        string RequestId,
        string? ClientResult
    );

    private sealed class QueuedEvent(string trigger, JsonNode? input)
    {
        public string Trigger { get; } = trigger;
        public JsonNode? Input { get; } = input;

        // Fixed once the event is first sent, so a retry carries exactly the same request.
        public EventRequest? Request { get; set; }
        public TaskCompletionSource<SendOutcome> Settle { get; } = NewOutcome();
    }

    private Task<SendOutcome> Enqueue(QueuedEvent entry)
    {
        _queue.Add(entry);
        Pump();
        Emit();
        return entry.Settle.Task;
    }

    private void Pump()
    {
        if (
            _sending
            || _resyncing
            || _disposed
            || _error is not null
            || _id is null
            || _confirmed is null
        )
            return;
        if (_queue.Count == 0)
            return;
        var next = _queue[0];

        if (next.Request is null)
        {
            if (!TryMint(out var requestId, out var unminted))
            {
                // The minter's failure fails this event alone; the queue goes on behind it.
                Finish(next, new SendOutcome.Failed(unminted));
                return;
            }
            // An event bound to the effect is sent without a prediction: what it leads to depends on the effect's result. So
            // is one that rests on a custom rule the predictor cannot evaluate, rather than a guess the server would refuse.
            var predicted = !Predicts(_confirmed.State, next.Trigger)
                ? null
                : _predictor.Advance(_confirmed, next.Trigger, next.Input?.DeepClone());
            string? clientResult = null;
            if (predicted is AdvanceResult.Transitioned t)
            {
                try
                {
                    clientResult = _predictor.NotNull().Serialize(t.Snapshot);
                }
                catch (Exception)
                {
                    // A prediction this client cannot write as canonical wire (a number past a double's range) is not
                    // sent: the server decides alone, as for an event the predictor refuses.
                }
            }
            next.Request = new EventRequest(_id, next.Trigger, next.Input, requestId, clientResult);
        }
        _sending = true;
        _ = DeliverAsync(next, next.Request, 0);
    }

    private async Task DeliverAsync(QueuedEvent entry, EventRequest request, int attempt)
    {
        ServerAnswer answer;
        try
        {
            answer = Answered(
                await _server
                    .EventAsync(
                        request.Id,
                        request.Trigger,
                        request.Input?.DeepClone(),
                        request.RequestId,
                        request.ClientResult,
                        _alive
                    )
                    .ConfigureAwait(true)
            );
        }
        catch (Exception ex)
        {
            if (_disposed || _error is not null)
                return;
            _lastFailed = request;
            _problem = TransportFailure(ex);
            Finish(entry, new SendOutcome.Failed(_problem));
            return;
        }
        if (_disposed || _error is not null)
            return;

        if (answer.Problem is not { } problem)
        {
            Delivered(entry, request, answer);
            return;
        }

        if (string.Equals(problem.Code, ClientOutdated, StringComparison.Ordinal))
        {
            Stop(new MachineError(ClientOutdated, problem.Message));
            return;
        }
        if (string.Equals(problem.Code, ServerOutdated, StringComparison.Ordinal))
        {
            if (attempt < _retryDelays.Count)
            {
                await Later(
                        attempt,
                        () => DeliverAsync(entry, request, attempt + 1),
                        () => Task.CompletedTask
                    )
                    .ConfigureAwait(true);
                return;
            }
            _lastFailed = request;
            _problem = Refusal(problem.Code, problem.Message);
            Finish(entry, new SendOutcome.Failed(_problem));
            return;
        }
        RefuseDelivery(entry, problem);
    }

    private void Delivered(QueuedEvent entry, EventRequest request, ServerAnswer answer)
    {
        var snapshot = answer.Snapshot.NotNull();
        Accept(snapshot, Source.Answer, out var unreadable);
        if (unreadable is not null)
        {
            // Applied, perhaps, but not an answer this client can hold; a retry replays it under the same request id.
            _lastFailed = request;
            _problem = unreadable;
            Finish(entry, new SendOutcome.Failed(unreadable));
            return;
        }
        // A confirmed event supersedes one that failed before it: resending that one now would apply it out of order.
        _lastFailed = null;
        _problem = null;
        Finish(entry, new SendOutcome.Confirmed(snapshot));
    }

    private void RefuseDelivery(QueuedEvent entry, ServerProblem problem)
    {
        if (string.Equals(problem.Code, ClientDivergence, StringComparison.Ordinal))
        {
            // The predictor and the server disagree about this step: what the client holds cannot be trusted, and the
            // next event would be predicted from it too, so it waits for the read.
            _resyncing = true;
            Reload(rowId: null);
        }
        _problem = Refusal(problem.Code, problem.Message);
        Finish(entry, new SendOutcome.Refused(_problem));
    }

    private void Finish(QueuedEvent entry, SendOutcome outcome)
    {
        _queue.Remove(entry);
        _sending = false;
        // The view the outcome is read against goes out first; the handlers hear of it once the queue has moved on.
        Publish();
        entry.Settle.TrySetResult(outcome);
        Pump();
        Emit();
    }

    // ── Syncing ────────────────────────────────────────────────────────────────────────────────

    private sealed record SyncRequest(
        string Target,
        PlannedEvent? Fields,
        IReadOnlyList<string> Navigation
    );

    private async Task<SyncOutcome> SyncAsync(long generation, SyncRequest request)
    {
        var outcome = await SyncCoreAsync(generation, request).ConfigureAwait(true);
        // Only the newest sync says whether the page is saved; a superseded one leaves it to the one that took over.
        if (generation == _syncGeneration && !_disposed)
        {
            _unsaved = outcome is not SyncOutcome.Synced;
            Emit();
        }
        return outcome;
    }

    private async Task<SyncOutcome> SyncCoreAsync(long generation, SyncRequest request)
    {
        var budget = 2 * _shape.StateCount;
        var sent = 0;
        var reread = false;
        // The revision the server answered this sync's fields event with, while that is the last event it confirmed.
        (long? Revision, bool Set) fieldsAnswered = default;
        while (true)
        {
            // Planned from what the server confirmed once nothing is in flight, queued or being read: when the event is
            // sent, not when the sync was asked for.
            while (!Settled())
            {
                if (generation != _syncGeneration)
                    return new SyncOutcome.Superseded();
                if (_error is not null)
                    return new SyncOutcome.Stopped(_error);
                if (_disposed)
                    return new SyncOutcome.Failed(DisposedProblem());
                if (Unready())
                    return new SyncOutcome.Failed(NotReadyProblem());
                var waiter = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                _syncWaiters.Add(waiter);
                await waiter.Task.ConfigureAwait(true);
            }
            if (generation != _syncGeneration)
                return new SyncOutcome.Superseded();

            if (PlanNext(request, fieldsAnswered, out var planEnded) is not { } next)
                return planEnded.NotNull();
            if (sent == budget)
                return new SyncOutcome.Exceeded();
            sent++;

            var outcome = await Enqueue(new QueuedEvent(next.Trigger, next.Input?.DeepClone()))
                .ConfigureAwait(true);
            if (generation != _syncGeneration)
                return new SyncOutcome.Superseded();
            fieldsAnswered =
                outcome is SendOutcome.Confirmed confirmed
                && string.Equals(next.Trigger, request.Fields?.Trigger, StringComparison.Ordinal)
                    ? (confirmed.Snapshot.Revision, true)
                    : default;
            if (SyncEnded(outcome, ref reread) is { } ended)
                return ended;
        }
    }

    // The next event to send toward the request's target, or null when the sync ends here: `ended` says how.
    private PlannedEvent? PlanNext(
        SyncRequest request,
        (long? Revision, bool Set) fieldsAnswered,
        out SyncOutcome? ended
    )
    {
        ended = null;
        switch (Plan(_confirmed.NotNull(), request))
        {
            case PlanResult.Planned { Events.Count: 0 }:
                ended = new SyncOutcome.Synced(ConfirmedSnapshot());
                return null;
            case PlanResult.Planned planned:
                return planned.Events[0];
            // At the target with only the fields event left, which rests on a rule this client cannot evaluate: the
            // server applied it there when it confirmed it, and nothing has been confirmed since.
            case PlanResult.Undetermined { Events.Count: 0 } undetermined
                when string.Equals(
                    undetermined.Trigger,
                    request.Fields?.Trigger,
                    StringComparison.Ordinal
                )
                    && string.Equals(
                        _confirmed.NotNull().State,
                        request.Target,
                        StringComparison.Ordinal
                    )
                    && fieldsAnswered.Set
                    && fieldsAnswered.Revision == _revision:
                ended = new SyncOutcome.Synced(ConfirmedSnapshot());
                return null;
            case PlanResult.Undetermined undetermined:
                // The events up to the edge, then the edge itself, which the controller sends with no prediction: the
                // fields event with the fields' input.
                return undetermined.Events.Count > 0 ? undetermined.Events[0]
                    : request.Fields is { } fields
                    && string.Equals(undetermined.Trigger, fields.Trigger, StringComparison.Ordinal)
                        ? fields
                    : new PlannedEvent(undetermined.Trigger);
            case PlanResult.Invalid invalid:
                ended = new SyncOutcome.Invalid(invalid.Trigger, invalid.Target)
                {
                    Code = invalid.Code,
                };
                return null;
            case PlanResult.Unreachable:
                ended = new SyncOutcome.Unreachable();
                return null;
            case null:
                ended = new SyncOutcome.Failed(
                    Refusal(
                        ClientOutdated,
                        "This client's engine cannot read the machine's IR, so it cannot plan."
                    )
                );
                return null;
            default:
                ended = new SyncOutcome.Exceeded();
                return null;
        }
    }

    // What a sent event's outcome ends the sync with, or null when the sync goes on.
    private SyncOutcome? SyncEnded(SendOutcome outcome, ref bool reread)
    {
        switch (outcome)
        {
            case SendOutcome.Confirmed:
                return null;
            case SendOutcome.Refused refused when Replans.Contains(refused.Problem.Code):
                if (reread)
                    return new SyncOutcome.Refused(refused.Problem);
                reread = true;
                // A divergence is read again already, and nothing is sent until it answers.
                if (
                    !string.Equals(refused.Problem.Code, ClientDivergence, StringComparison.Ordinal)
                )
                    Reload(rowId: null);
                return null;
            case SendOutcome.Refused refused:
                return new SyncOutcome.Refused(refused.Problem);
            case SendOutcome.Failed failed:
                return new SyncOutcome.Failed(failed.Problem);
            case SendOutcome.Stopped stopped:
                return new SyncOutcome.Stopped(stopped.Error);
        }
        return null;
    }

    // Nothing in flight, queued or being read, and a snapshot confirmed to plan from.
    private bool Settled() =>
        !_disposed
        && _error is null
        && _id is not null
        && _confirmed is not null
        && _queue.Count == 0
        && !_sending
        && !_reloading
        && !_resyncing;

    // Every waiting sync looks again at whether it may go on.
    private void WakeSyncs()
    {
        if (_syncWaiters.Count == 0)
            return;
        var waiters = _syncWaiters;
        _syncWaiters = [];
        foreach (var waiter in waiters)
            waiter.TrySetResult();
    }

    // The predictor's planner, or without one the machine built from the manifest's IR; null when this engine cannot read
    // the IR.
    private PlanResult? Plan(Snapshot confirmed, SyncRequest request)
    {
        if (_predictor is not null)
            return _predictor.Plan(confirmed, request.Target, request.Fields, request.Navigation);
        try
        {
            _planner ??= new IrMachine((JsonObject)_ir.DeepClone());
        }
        catch (ArgumentException)
        {
            return null;
        }
        return _planner.Plan(confirmed, request.Target, request.Fields, request.Navigation);
    }

    private ServerSnapshot ConfirmedSnapshot() =>
        new()
        {
            RowId = _rowId,
            Revision = _revision,
            State = _confirmed.NotNull().State,
            Context = (JsonObject)_confirmed.Context.DeepClone(),
            DueAtKnown = true,
            DueAt = _dueAt,
        };

    // ── Stopping and timing ────────────────────────────────────────────────────────────────────

    private void Stop(MachineError error)
    {
        if (_error is not null || _disposed)
            return;
        _error = error;
        _status = MachineStatus.Stopped;
        Close();
        _ = CancelAndDisposeAsync(_timers);
        _timers = new CancellationTokenSource();
        _sending = false;
        var stranded = _queue.ToList();
        _queue.Clear();
        Publish();
        foreach (var queued in stranded)
            queued.Settle.TrySetResult(new SendOutcome.Stopped(error));
        SettleStart(new SendOutcome.Stopped(error));
        WakeSyncs();
        Emit();
    }

    // Cancels a source and disposes it once its callbacks ran. The token reads as cancelled as soon as this returns; a
    // delay waiting on it resumes on the loop afterwards, as it would after Cancel.
    private static async Task CancelAndDisposeAsync(CancellationTokenSource source)
    {
        await source.CancelAsync().ConfigureAwait(true);
        source.Dispose();
    }

    // Runs `next` after the attempt's delay, or `exhausted` at once when there is none left. Completes once whichever
    // ran has, or once the controller stops or is disposed before the delay ends.
    private Task Later(int attempt, Func<Task> next, Func<Task> exhausted)
    {
        if (attempt >= _retryDelays.Count)
            return exhausted();
        // Disposed: the timers are gone, and nothing more is retried.
        if (_disposed)
            return Task.CompletedTask;
        return DelayThen(_retryDelays[attempt], _timers.Token, next);
    }

    private async Task DelayThen(TimeSpan delay, CancellationToken token, Func<Task> next)
    {
        try
        {
            await Task.Delay(delay, _time, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!_disposed && _error is null)
            await next().ConfigureAwait(true);
    }

    // An answer with neither a snapshot nor a problem is not one: it fails as a transport failure would.
    private static ServerAnswer Answered(ServerAnswer answer) =>
        answer.Problem is null && answer.Snapshot is null
            ? throw new InvalidOperationException(
                "The server answered without a snapshot or a problem."
            )
            : answer;

    private static SendOutcome DisposedOutcome() => new SendOutcome.Failed(DisposedProblem());

    private static MachineProblem DisposedProblem() =>
        Refusal(
            ClientProblemCodes.Disposed,
            "The controller was disposed before the server answered."
        );

    private static MachineProblem NotReadyProblem() =>
        Refusal(
            ClientProblemCodes.NotReady,
            "There is no instance to send to: the start was refused or failed, or the first read gave up."
        );

    private static MachineProblem Refusal(string code, string message) =>
        new(MachineProblemKind.Rejected, code, message);

    private static MachineProblem TransportFailure(Exception ex) =>
        new(
            MachineProblemKind.Transport,
            ClientProblemCodes.TransportError,
            string.IsNullOrEmpty(ex.Message) ? "The server could not be reached." : ex.Message
        );

    // Publishes the view and tells every handler. Never throws: a handler's exception is its own, and must not leave a
    // send unsettled or the queue stuck behind it.
    private void Emit()
    {
        if (_disposed)
            return;
        Publish();
        WakeSyncs();
        if (Changed is not { } changed)
            return;
        foreach (var handler in changed.GetInvocationList())
        {
            try
            {
                ((EventHandler)handler)(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"A ServerMachineController.Changed handler threw: {ex}");
            }
        }
    }

    private void Publish()
    {
        if (!_disposed)
            Volatile.Write(ref _view, BuildView());
    }

    private MachineView BuildView() =>
        new()
        {
            Status = _status,
            Id = _id,
            Snapshot = Predicted(),
            Confirmed = _confirmed,
            RowId = _rowId,
            Revision = _revision,
            DueAt = _dueAt,
            Pending = _queue.Count > 0,
            Problem = _problem,
            Error = _error,
            Unsaved = _unsaved,
        };

    // Whether the predictor can tell what `trigger` leads to from `state`: there is one, the trigger is not bound to the
    // effect, and no edge it could take rests on a custom rule the predictor holds no handler for.
    [MemberNotNullWhen(true, nameof(_predictor))]
    private bool Predicts(string state, string trigger) =>
        _predictor is not null
        && !_shape.EffectTriggers.Contains(trigger)
        && (_predictor is not IPartialPredictor partial || partial.Predicts(state, trigger));

    // The predictor that predicts `trigger` from `state` with the device's clock, when the event rests on the time of
    // the move and nothing else it lacks; null for any other.
    private IPartialPredictor? Clocked(string state, string trigger) =>
        _predictor is IPartialPredictor partial
        && !_shape.EffectTriggers.Contains(trigger)
        && partial.Clocked(state, trigger)
            ? partial
            : null;

    private Facts Now() => new(_time.GetUtcNow());

    // The confirmed snapshot with every pending event the predictor allows applied in order, up to the first one bound to
    // the effect or resting on a custom rule it cannot evaluate: what the page will show if the server agrees. An event
    // that reads the time is shown as the device's clock has it.
    private Snapshot? Predicted()
    {
        if (_confirmed is null || _status == MachineStatus.Stopped || _predictor is null)
            return _confirmed;
        var shown = _confirmed;
        foreach (var queued in _queue)
        {
            AdvanceResult result;
            if (Clocked(shown.State, queued.Trigger) is { } clocked)
                result = clocked.Advance(shown, queued.Trigger, queued.Input?.DeepClone(), Now());
            else if (Predicts(shown.State, queued.Trigger))
                result = _predictor.Advance(shown, queued.Trigger, queued.Input?.DeepClone());
            else
                break;
            if (result is AdvanceResult.Transitioned next)
                shown = next.Snapshot;
        }
        return shown;
    }

    private sealed class Closer(Action close) : IDisposable
    {
        public void Dispose() => close();
    }
}
