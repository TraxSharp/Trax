using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Core.Monad;
using Trax.Core.Train;
using Trax.Effect.Attributes;
using Trax.Effect.Exceptions;
using Trax.Effect.Extensions;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Effect.Services.Checkpoints;
using Trax.Effect.Services.Decisions;
using Trax.Effect.Services.EffectRunner;
using Trax.Effect.Services.JunctionEffectRunner;
using Trax.Effect.Services.JunctionEvents;
using Trax.Effect.Services.LifecycleHookOutputPolicy;
using Trax.Effect.Services.LifecycleHookRunner;

namespace Trax.Effect.Services.ServiceTrain;

/// <summary>
/// Extends the base Train class to add database tracking and logging capabilities.
/// This class automatically records execution details including inputs, outputs,
/// execution time, and error information to a persistent store.
/// </summary>
/// <typeparam name="TIn">The input type for the train</typeparam>
/// <typeparam name="TOut">The output type for the train</typeparam>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/trains-and-junctions/service-train">SDK reference</seealso>
public abstract class ServiceTrain<TIn, TOut> : Train<TIn, TOut>, IServiceTrain<TIn, TOut>
{
    /// <summary>
    /// Database Metadata row associated with the train. Contains all tracking information
    /// about this execution including inputs, outputs, timing, and error details.
    /// </summary>
    [JsonIgnore]
    public Metadata? Metadata { get; internal set; }

    /// <summary>
    /// The parent metadata ID for this train, used to establish parent-child relationships
    /// between trains. Set automatically when a train is scheduled as a dependent of another train.
    /// </summary>
    public long? ParentId { get; internal set; }

    /// <summary>
    /// The EffectRunner is responsible for managing all effect providers and persisting
    /// metadata to the underlying storage systems.
    /// </summary>
    [Inject]
    [JsonIgnore]
    public IEffectRunner? EffectRunner { get; set; }

    /// <summary>
    /// Runs the junction effects (junction logger, junction progress) around each
    /// <see cref="EffectJunction.EffectJunction{TIn,TOut}"/> in this train. Filled by property injection when the
    /// train is resolved; <see cref="Run(TIn, CancellationToken)"/> throws when it is <see langword="null"/>.
    /// </summary>
    [Inject]
    [JsonIgnore]
    public IJunctionEffectRunner? JunctionEffectRunner { get; set; }

    /// <summary>
    /// Fires the registered lifecycle hooks (broadcaster, GraphQL subscriptions, your own
    /// <c>AddLifecycleHook</c> registrations) when the run starts, completes, fails or is cancelled. Filled by
    /// property injection from the run's scope; <see cref="Run(TIn, CancellationToken)"/> throws when it is
    /// <see langword="null"/>.
    /// </summary>
    [Inject]
    [JsonIgnore]
    public ILifecycleHookRunner? LifecycleHookRunner { get; set; }

    /// <summary>
    /// Logger specific to this train type, used for recording diagnostic information.
    /// </summary>
    [Inject]
    [JsonIgnore]
    public ILogger<ServiceTrain<TIn, TOut>>? Logger { get; set; }

    /// <summary>
    /// The service provider used to resolve dependencies within the train.
    /// </summary>
    [Inject]
    [JsonIgnore]
    public IServiceProvider? ServiceProvider { get; set; }

    /// <summary>
    /// The clock the run's times are read from: the container's <see cref="TimeProvider"/> when it
    /// registers one (AddTrax registers the system's), and the system's when the train has no
    /// container.
    /// </summary>
    internal TimeProvider Clock =>
        ServiceProvider?.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;

    /// <summary>
    /// The canonical (interface) name for this train, set during DI registration.
    /// When null, falls back to the concrete type's FullName.
    /// </summary>
    [JsonIgnore]
    public string? CanonicalName { get; set; }

    /// <summary>
    /// Gets the typed input that was passed to this train. Set before the chain
    /// runs, so it is available in all lifecycle hooks: <see cref="OnStarted"/>,
    /// <see cref="OnCompleted"/>, <see cref="OnFailed"/>, and <see cref="OnCancelled"/>.
    /// </summary>
    /// <remarks>
    /// Throws <see cref="ChainDeclarationException"/> while the chain is being read, because
    /// <c>Junctions()</c> is then run to record its declaration and no input exists.
    ///
    /// Also returns the input inside <see cref="QueueSubjectKey"/> and <see cref="OnQueue"/>,
    /// which run on an instance that has not run, when the enqueue path hands it over through
    /// <see cref="EnterQueueHooks"/>. A Trax.Mediator that predates that method does not, and
    /// <c>TrainInput</c> then returns <see langword="default"/> there; the hook's <c>metadata</c> argument
    /// carries the input on every version. Anywhere else a train with no metadata carrying an
    /// input returns <see langword="default"/>.
    /// </remarks>
    [MaybeNull]
    protected TIn TrainInput =>
        IsDeclaringChain ? throw new ChainDeclarationException(TrainName, nameof(TrainInput))
        : Metadata is not null ? (Metadata.GetInputObject() is TIn typed ? typed : default)
        : QueueHookFrame.Find(_queueHookFrame.Value, this) is { } frame ? frame.Input
        : default;

    // Static so that it costs nothing on a train that is never enqueued, and an AsyncLocal because
    // one scoped instance can run the hooks of two concurrent enqueues on a shared scope. Each
    // frame names the instance it belongs to, so another instance of the same train type on the
    // same flow does not see it.
    private static readonly AsyncLocal<QueueHookFrame?> _queueHookFrame = new();

    /// <summary>
    /// Makes the input carried by <paramref name="metadata"/> what <c>TrainInput</c> returns on
    /// this instance, for the current async flow, until the returned scope is disposed. The
    /// enqueue path calls it around <see cref="QueueSubjectKey"/> and <see cref="OnQueue"/>, which
    /// run on an instance that has not run and has no <see cref="Metadata"/> of its own.
    /// </summary>
    /// <remarks>
    /// It sets neither <see cref="Metadata"/> nor anything a later run reads: a run initializes its
    /// own metadata, and a scoped instance resolved again in the same scope must not inherit an
    /// enqueue's. Disposing the scope restores what <c>TrainInput</c> returned before. Consumers do
    /// not call it.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The train already has metadata, because it has run or is running. It reads its own input.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="metadata"/> carries no input of type <typeparamref name="TIn"/>.
    /// </exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public IDisposable EnterQueueHooks(Metadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        RefuseOutsideItsHost();

        if (Metadata is not null)
            throw new InvalidOperationException(
                $"{TrainName} already has metadata, so it has run or is running and reads its own "
                    + "input. The queue hooks run on an instance that has not run."
            );

        if (metadata.GetInputObject() is not TIn input)
            throw new ArgumentException(
                $"The metadata handed to {TrainName} carries no input of type "
                    + $"{typeof(TIn).Name}, the train's input type.",
                nameof(metadata)
            );

        var outer = _queueHookFrame.Value;
        _queueHookFrame.Value = new QueueHookFrame(this, input, outer);

        return new QueueHookScope(outer);
    }

    private sealed record QueueHookFrame(
        ServiceTrain<TIn, TOut> Train,
        TIn Input,
        QueueHookFrame? Outer
    )
    {
        public static QueueHookFrame? Find(QueueHookFrame? frame, ServiceTrain<TIn, TOut> train)
        {
            for (; frame is not null; frame = frame.Outer)
                if (ReferenceEquals(frame.Train, train))
                    return frame;

            return null;
        }
    }

    private sealed class QueueHookScope(QueueHookFrame? outer) : IDisposable
    {
        public void Dispose() => _queueHookFrame.Value = outer;
    }

    /// <summary>
    /// Gets the typed output produced by this train. Set after a successful run, so it is
    /// only meaningful in <see cref="OnCompleted"/>. Returns <see langword="default"/> in
    /// <see cref="OnStarted"/>, <see cref="OnFailed"/>, and <see cref="OnCancelled"/>
    /// because the train either hasn't run yet, failed before producing output, or was cancelled.
    /// </summary>
    /// <remarks>
    /// Throws <see cref="ChainDeclarationException"/> while the chain is being read, because
    /// <c>Junctions()</c> is then run to record its declaration and no output exists. Returns
    /// <see langword="default"/> in <see cref="QueueSubjectKey"/> and <see cref="OnQueue"/>, which are
    /// called on an instance that has not run and has no metadata.
    /// </remarks>
    [MaybeNull]
    protected TOut TrainOutput =>
        IsDeclaringChain ? throw new ChainDeclarationException(TrainName, nameof(TrainOutput))
        : Metadata is not null && Metadata.GetOutputObject() is TOut typed ? typed
        : default;

    /// <summary>
    /// Gets the canonical train name. Prefers the interface name set at registration time
    /// via <c>AddScopedTraxRoute</c>, falling back to the concrete type's FullName for
    /// trains resolved outside of DI.
    /// </summary>
    public string TrainName =>
        CanonicalName
        ?? GetType().FullName
        ?? throw new TrainException($"Could not find FullName for ({GetType().Name})");

    /// <summary>
    /// Called after the train's metadata is initialized and persisted, before the chain runs.
    /// Override to add per-train startup logic. Exceptions are caught and logged — they will not
    /// prevent the train from running.
    /// </summary>
    protected virtual Task OnStarted(Metadata metadata, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Called after a successful run, after output is persisted and global hooks have fired.
    /// Override to add per-train completion logic (e.g., notifications, cache invalidation).
    /// Exceptions are caught and logged — they will not cause the train to report failure.
    /// </summary>
    protected virtual Task OnCompleted(Metadata metadata, CancellationToken ct) =>
        Task.CompletedTask;

    /// <summary>
    /// Called after a failed run, after failure state is persisted and global hooks have fired.
    /// Override to add per-train failure handling (e.g., alerting).
    /// Exceptions are caught and logged — they will not mask the original failure.
    /// An <see cref="OperationCanceledException"/> nothing asked for, such as an
    /// <c>HttpClient</c> timeout, is a failure and lands here, not in <see cref="OnCancelled"/>.
    /// </summary>
    protected virtual Task OnFailed(Metadata metadata, Exception exception, CancellationToken ct) =>
        Task.CompletedTask;

    /// <summary>
    /// Called after a cancellation this run was asked for, after cancellation state is persisted
    /// and global hooks have fired: the train's own token was cancelled, or the persisted cancel
    /// flag was set. Override to add per-train cancellation handling.
    /// Exceptions are caught and logged.
    /// </summary>
    protected virtual Task OnCancelled(Metadata metadata, CancellationToken ct) =>
        Task.CompletedTask;

    /// <summary>
    /// Identifies the thing this mutation touches, so two entries naming the same subject are not
    /// dispatched at the same time. Returns null by default, which means no serialization.
    /// </summary>
    /// <remarks>
    /// Called at enqueue time with a metadata carrying the input, so the key can vary per mutation
    /// rather than being fixed per train. Read it with <c>metadata.GetInput&lt;T&gt;()</c>, or with
    /// <c>TrainInput</c> when the enqueue path supplies it through <see cref="EnterQueueHooks"/>.
    ///
    /// Throwing aborts the enqueue. That is deliberate: a key that cannot be computed must not
    /// silently become null, because that would drop the serialization guarantee at exactly the
    /// moment the caller was relying on it.
    ///
    /// The key is compared as an exact, case-sensitive string across every train, so two trains
    /// returning the same key serialize against each other. Prefix it with something the train
    /// owns when that is not what you want. Only entries created through the mediator's queue
    /// path carry a key; work queued from a manifest is not about a record and has no subject.
    /// </remarks>
    protected virtual string? QueueSubjectKey(Metadata metadata) => null;

    /// <summary>
    /// Whether this train's queue entry should be held unconfirmed until its <see cref="OnQueue"/>
    /// hook has returned. Defaults to false: the entry is dispatchable the moment it is written.
    /// </summary>
    /// <remarks>
    /// Override to true when the hook's side-effect lives outside Trax's own data context. A
    /// separate <c>DbContext</c> has its own connection and therefore its own transaction, so it
    /// cannot be rolled back with the entry. Deferring promotion does not make the two atomic, but
    /// it makes a failure between them findable: the entry is left unconfirmed instead of the
    /// side-effect being left with no entry, and the scheduler's stale-entry sweep resolves it.
    ///
    /// A deferring train's hook runs after its entry is committed, so there is no enqueue
    /// transaction to join and <c>IEnqueueContextAccessor.Current</c> is null inside it.
    ///
    /// Has no effect unless <see cref="OnQueue"/> is also overridden.
    /// </remarks>
    protected virtual bool DeferQueuePromotion => false;

    /// <summary>
    /// Called synchronously at ENQUEUE time, inside the mediator's queue path. Does NOT fire on
    /// the synchronous run path, and does NOT fire again when the background dispatcher later runs
    /// the train.
    /// </summary>
    /// <remarks>
    /// For most trains the hook runs before the work queue row is committed, and writes it tracks
    /// on <c>IEnqueueContextAccessor.Current</c> commit in the same transaction as the row. For a
    /// train with <see cref="DeferQueuePromotion"/> set, the row is committed first, unconfirmed,
    /// and confirmed once the hook returns.
    ///
    /// Unlike <see cref="OnStarted"/>/<see cref="OnCompleted"/>/<see cref="OnFailed"/>, an
    /// exception thrown here is NOT swallowed: it propagates out of the enqueue call and aborts
    /// the enqueue, leaving no dispatchable work queue row. Use this only for work that must
    /// succeed for the mutation to be accepted.
    ///
    /// Idempotency: the deferred background run re-executes the full <c>Junctions()</c> chain,
    /// so any effect you perform here will be performed again by the chain when the job runs.
    /// Make it idempotent.
    ///
    /// The train is not initialized at enqueue time, so <see cref="Metadata"/> is null. The input is
    /// on the passed <paramref name="metadata"/> (<c>metadata.GetInput&lt;T&gt;()</c>), and
    /// <c>TrainInput</c> returns it too when the enqueue path supplies it through
    /// <see cref="EnterQueueHooks"/>. Use <c>metadata.ExternalId</c> to correlate with the eventual
    /// run (the run executes under the same ExternalId). <c>Id</c>, <c>ManifestId</c>, and
    /// <c>ScheduledTime</c> are unset because no run exists yet.
    /// </remarks>
    protected virtual Task OnQueue(Metadata metadata, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Overrides the base Train Run method to add database tracking and logging capabilities.
    /// </summary>
    /// <remarks>
    /// Sealed, as are the other overloads: a service train does its work in <c>Junctions()</c>,
    /// and <c>Run</c> owns the metadata row, the lifecycle hooks and the outcome write around it.
    /// Trax.Effect's docs/adr/0009 records why.
    ///
    /// Each call records its own metadata row: running the same instance again starts a new
    /// row, with a new <c>ExternalId</c> unless one was set for it, and leaves the previous run's
    /// record as it was. An instance carries the state of the run in progress, so it runs one
    /// execution at a time and is not shared between concurrent callers, which is why a service
    /// train cannot be registered as a singleton.
    /// </remarks>
    /// <param name="input">The input data for the train</param>
    /// <param name="cancellationToken">Token to monitor for cancellation requests</param>
    /// <returns>The result of the train execution</returns>
    public sealed override async Task<TOut> Run(
        TIn input,
        CancellationToken cancellationToken = default
    )
    {
        CancellationToken = cancellationToken;

        await BeginRunRecord().ConfigureAwait(false);

        Metadata.AssertLoaded();

        // Set in this frame so the rest of this run, and only this run, sees it: a log line written
        // through ILogger is stored against the run that wrote it, once the row has its id. A run
        // started inside another one replaces the outer run here rather than inheriting it.
        CurrentRun.Metadata = Metadata;

        await RecordStart(input).ConfigureAwait(false);

        // Everything up to the result is captured rather than allowed to propagate, so a failure
        // takes exactly one path: the terminal write and the failure hooks run once. Rethrowing
        // from inside a try whose catch also finishes the train ran both of them twice.
        Either<Exception, TOut> result;
        CheckpointRun? checkpoints = null;

        try
        {
            await RunStartedHooks().ConfigureAwait(false);

            // Set in this frame, not in a helper, so the run's own async flow carries it and no
            // other run's does. A run that names one to replay and cannot replay it fails here,
            // before it asks anything.
            DecisionRun.Current = await BeginDecisions().ConfigureAwait(false);

            // A run that resumes an earlier one skips to its checkpoint; one that cannot runs from
            // the top. Its checkpoints are stored against this run. See Trax.Docs/adr/0047.
            checkpoints =
                Metadata.Id > 0 ? new CheckpointRun(Metadata.Id, () => Declared()?.Hash) : null;
            CheckpointRun.Current = checkpoints;
            Resume = await BeginResume(input).ConfigureAwait(false);

            // The same for the run's junction events, when the host publishes them
            // (AddJunctionEvents): its junctions and decisions report against this run only.
            JunctionEventRun.Current = await BeginJunctionEvents().ConfigureAwait(false);

            Logger?.LogTrace("Running Train: ({TrainName})", TrainName);
            result = await RunEither(input).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            result = e;
        }
        finally
        {
            ClearRunState();
        }

        if (result.IsLeft)
        {
            var exception = result.Swap().ValueUnsafe();
            await RecordAndReportFailure(result, exception).ConfigureAwait(false);
            ExceptionDispatchInfo.Capture(exception).Throw();
        }

        return await CompleteRun(result, checkpoints).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the train's services and gives this run its own metadata row, unless the caller
    /// passed one in for it.
    /// </summary>
    private async Task BeginRunRecord()
    {
        EffectRunner.AssertLoaded();
        JunctionEffectRunner.AssertLoaded();
        LifecycleHookRunner.AssertLoaded();
        ServiceProvider.AssertLoaded();

        // Each Run is its own execution with its own row. A scoped instance resolved once and run
        // twice would otherwise write the second run over the first's terminal row, losing the
        // first outcome. Metadata the caller passed through an overload below is this run's row.
        if (_metadataSuppliedForRun)
            _metadataSuppliedForRun = false;
        else
        {
            if (Metadata is not null)
                ForgetPreviousRun();

            await this.InitializeServiceTrain().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Clears the run's decision, junction-event and checkpoint state once its junctions are done.
    /// Synchronous, so the values it clears are cleared in the calling run's own flow.
    /// </summary>
    private void ClearRunState()
    {
        // The run decides nothing after its junctions, so its decision state goes now, on
        // every path, rather than with whatever terminal write or hook comes next.
        DecisionRun.Current = null;
        JunctionEventRun.Current = null;
        CheckpointRun.Current = null;
        Resume = null;
    }

    /// <summary>
    /// Records a completed run and reports it to the hooks; returns its output.
    /// </summary>
    private async Task<TOut> CompleteRun(Either<Exception, TOut> result, CheckpointRun? checkpoints)
    {
        Metadata.AssertLoaded();

        var output = result.Unwrap();
        var unrecordedOutcome = await RecordCompletion(result, output, checkpoints)
            .ConfigureAwait(false);

        // The hooks report what happened, not what the store could hold: the output the store
        // refused is what they publish, in place of the placeholder that was stored.
        unrecordedOutcome?.Restore(Metadata);

        // Hooks read the output as serialized JSON. When the parameter effect wrote the stored
        // copy they get that; otherwise one is built here, AFTER the outcome is saved so it is not
        // persisted, through the same decision and ceiling as the stored copy: an output the host
        // excluded is not serialized for the hooks either, and any copy is bounded, because the
        // broadcaster, GraphQL and SignalR hooks publish it to other processes and subscribers.
        // A train that withholds its output gives the hooks none, serialized or as the object: no
        // copy is built (the parameter effect stored none either), and a copy any other effect wrote
        // is set aside while they run and put back after, so the tracked row is unchanged.
        var withheld = OutputWithheldFromHooks ? Metadata.Output : null;
        if (OutputWithheldFromHooks)
        {
            Metadata.Output = null;
            Metadata.SetOutputObject(value: null);
        }
        else if (Metadata.Output is null)
            SerializeOutputForHooks();

        await ReportCompletion(output, withheld).ConfigureAwait(false);

        // Back to what was stored, so a later save of this tracked row does not send the refused
        // content again.
        unrecordedOutcome?.Drop(Metadata);

        return output;
    }

    /// <summary>
    /// Puts the run's input and its first flags on the row and writes it, before the junctions run.
    /// </summary>
    private async Task RecordStart(TIn input)
    {
        Metadata.AssertLoaded();
        EffectRunner.AssertLoaded();
        ServiceProvider.AssertLoaded();

        // The input goes on the row before its first write, so the InProgress row already carries
        // it. A process that dies mid-run (a Lambda timeout, an OOM kill, a deploy) writes nothing
        // after this, and those are the runs whose input is most needed. Update, not just the
        // in-memory object: the providers save in registration order, so a data provider
        // registered before the parameter effect would flush before the input was serialized.
        // Setting it here also makes the typed input available to OnStarted, as it is to
        // OnCompleted and OnFailed.
        Metadata.SetInputObject(input);

        // Before the first write, so the parameter effect never stores the output of a train that withholds it.
        Metadata.OutputWithheld = OutputWithheldFromHooks;

        // On the first write too, so a replay of this run can tell that its decisions were
        // recorded even when it dies before it ends. See Trax.Docs/adr/0041.
        Metadata.DecisionsRecorded =
            ServiceProvider.GetService(typeof(IDecisionRunRecorder)) is not null;

        // A manifest's retry on a host that records no decisions cannot replay, and asks afresh
        // (BeginDecisions). Marked on the first write, so a run that dies mid-way carries it too,
        // and a later replay of it stops here instead of going on to the run it named.
        if (
            !Metadata.DecisionsRecorded
            && Metadata.ReplayDecisionsOf is not null
            && Metadata.ManifestId is not null
        )
            Metadata.ReplayAbandoned = true;

        // The chain this run runs, by its hash, when the host has already read it (its startup
        // check does), so a run graph drawn later on a changed chain can say so. Never read here:
        // a train that declares no checkpoint never has its chain read by a run.
        Metadata.ChainHash ??= DeclaredChains.Known(GetType())?.Hash;
        await EffectRunner.Update(Metadata).ConfigureAwait(false);

        // Not the caller's token, for the same reason SaveOutcome does not take it. An
        // already-cancelled caller, which is what a host shutting down or a timed-out request
        // looks like, made this throw before the try below, so nothing terminal was written: the
        // row sat Pending until StalePendingTimeout and the reaper then recorded Failed, which a
        // manifest counts toward retries and dead letters. Persisting it regardless costs one
        // write and lets the cancellation surface inside the try, where it is recorded as what it
        // is.
        await SaveStart().ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the registered OnStarted hooks, then the train's own override, whose failure is logged.
    /// A train confined to another host is refused first, before any of its own code and inside
    /// the run's try, so the refusal is recorded as the run's failure.
    /// </summary>
    private async Task RunStartedHooks()
    {
        RefuseOutsideItsHost();

        Metadata.AssertLoaded();
        LifecycleHookRunner.AssertLoaded();

        await LifecycleHookRunner.OnStarted(Metadata, CancellationToken).ConfigureAwait(false);

        try
        {
            await OnStarted(Metadata, CancellationToken).ConfigureAwait(false);
        }
        catch (Exception hookEx)
        {
            Logger?.LogError(
                hookEx,
                "Train-level OnStarted hook threw for train ({TrainName}).",
                TrainName
            );
        }
    }

    /// <summary>
    /// The run's junction-event state, when the host publishes junction events; null otherwise.
    /// </summary>
    private async Task<JunctionEventRun?> BeginJunctionEvents()
    {
        Metadata.AssertLoaded();
        ServiceProvider.AssertLoaded();

        return
            ServiceProvider.GetService(typeof(JunctionEventPublisher))
                is JunctionEventPublisher junctionEvents
            ? await junctionEvents
                .BeginAsync(Metadata, GetType(), ServiceProvider, CancellationToken, this)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Logs and records a failed or cancelled run, then runs the hooks that match the recorded
    /// state. The caller rethrows the failure.
    /// </summary>
    private async Task RecordAndReportFailure(Either<Exception, TOut> result, Exception exception)
    {
        Metadata.AssertLoaded();

        Logger?.LogError(
            "Caught Exception ({Type}) with Message ({Message}).",
            exception.GetType(),
            exception.Message
        );

        // The train's own failure is what the caller needs. If recording it fails too, that
        // is logged and the failure still propagates, with its hooks; the stale-run reaper
        // fails a row left in progress.
        UnrecordedContent? unrecorded = null;
        try
        {
            await this.FinishServiceTrain(result).ConfigureAwait(false);
            unrecorded = await SaveOutcome().ConfigureAwait(false);
        }
        catch (Exception recordEx)
        {
            Logger?.LogError(
                recordEx,
                "Could not record the failure of train ({TrainName}); the original failure still propagates.",
                TrainName
            );
        }

        // The hooks report what happened, not what the store could hold.
        unrecorded?.Restore(Metadata);

        // The same test FinishServiceTrain used to choose Cancelled over Failed, so the hooks
        // that fire always match the state that was recorded.
        if (this.IsRequestedCancellation(exception))
            await ReportCancelled().ConfigureAwait(false);
        else
            await ReportFailed(exception).ConfigureAwait(false);

        unrecorded?.Drop(Metadata);
    }

    /// <summary>
    /// Runs the registered OnCancelled hooks, then the train's own override, whose failure is
    /// logged.
    /// </summary>
    private async Task ReportCancelled()
    {
        Metadata.AssertLoaded();
        LifecycleHookRunner.AssertLoaded();

        // Registered lifecycle hooks do not take the caller's token, for the reason
        // SaveOutcome does not: reporting the outcome is not part of the work the caller
        // cancelled. Handed that token, a hook that passes it to a publish (the broadcaster
        // passes it to BasicPublishAsync, the GraphQL hook to SendAsync) is cancelled by the
        // very cancellation it is reporting, and LifecycleHookRunner swallows hook failures
        // by design, so the event is dropped with nothing to show for it. A run that
        // completes despite cancellation loses its Completed event the same way.
        await LifecycleHookRunner
            .OnCancelled(Metadata, CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            // The train's own override keeps the caller's token: it is consumer code that
            // may legitimately want to honour the cancellation, and
            // TrainLifecycleOverrideTests pins the passthrough deliberately.
            await OnCancelled(Metadata, CancellationToken).ConfigureAwait(false);
        }
        catch (Exception hookEx)
        {
            Logger?.LogError(
                hookEx,
                "Train-level OnCancelled hook threw for train ({TrainName}).",
                TrainName
            );
        }
    }

    /// <summary>
    /// Runs the registered OnFailed hooks, then the train's own override, whose failure is logged.
    /// </summary>
    private async Task ReportFailed(Exception exception)
    {
        Metadata.AssertLoaded();
        LifecycleHookRunner.AssertLoaded();

        // Not the caller's token; see the OnCancelled branch above.
        await LifecycleHookRunner
            .OnFailed(Metadata, exception, CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            // The train's own override keeps the caller's token; see OnCancelled above.
            await OnFailed(Metadata, exception, CancellationToken).ConfigureAwait(false);
        }
        catch (Exception hookEx)
        {
            Logger?.LogError(
                hookEx,
                "Train-level OnFailed hook threw for train ({TrainName}).",
                TrainName
            );
        }
    }

    /// <summary>
    /// Records a completed run's output and outcome, and forgets its checkpoints. Returns the
    /// content the store refused, if any.
    /// </summary>
    private async Task<UnrecordedContent?> RecordCompletion(
        Either<Exception, TOut> result,
        TOut output,
        CheckpointRun? checkpoints
    )
    {
        Metadata.AssertLoaded();
        EffectRunner.AssertLoaded();

        Logger?.LogTrace("({TrainName}) completed successfully.", TrainName);
        Metadata.SetOutputObject(output);

        // A run a machine state invoked carries the output its OnDone edges read, in this same
        // terminal write: once the row says Completed, the output is there for whichever host
        // applies the outcome, after any crash. Never metadata.Output, which is redacted and
        // bounded by host policy. See Trax.Docs/adr/0046.
        if (Metadata.RecordInvokeOutput(output, typeof(TOut)) is { } unserializable)
            Logger?.LogError(
                unserializable,
                "The output of train ({TrainName}) could not be recorded for the state machine that "
                    + "invoked it; the machine treats the run as failed.",
                TrainName
            );

        // A failure to record a completed run propagates as it is. It is not turned into a
        // Failed outcome: the work happened, and recording that it failed would be false.
        await EffectRunner.Update(Metadata).ConfigureAwait(false);
        await this.FinishServiceTrain(result).ConfigureAwait(false);
        var unrecordedOutcome = await SaveOutcome().ConfigureAwait(false);

        if (checkpoints is { Wrote: true })
            await ForgetCheckpoints().ConfigureAwait(false);

        return unrecordedOutcome;
    }

    /// <summary>
    /// Builds the hooks' serialized copy of the output, masked and bounded as the stored one is,
    /// when the host's policy allows one.
    /// </summary>
    private void SerializeOutputForHooks()
    {
        Metadata.AssertLoaded();
        ServiceProvider.AssertLoaded();

        var outputObject = Metadata.GetOutputObject();
        var ceiling = (
            ServiceProvider.GetService(typeof(ILifecycleHookOutputPolicy))
                as ILifecycleHookOutputPolicy
            ?? new DefaultLifecycleHookOutputPolicy()
        ).MaxCopyBytes(TrainName);

        if (outputObject is not null && ceiling is not null)
        {
            try
            {
                // Masked as the stored output is.
                Metadata.Output = Utils.TraxBoundedJson.Serialize(
                    outputObject,
                    Utils.TraxRedaction.WithRedaction(
                        Configuration
                            .TraxEffectConfiguration
                            .TraxEffectConfiguration
                            .StaticSystemJsonSerializerOptions
                    ),
                    ceiling
                );
            }
            catch (Exception ex)
            {
                Logger?.LogDebug(
                    ex,
                    "Failed to serialize output for lifecycle hooks in train ({TrainName}).",
                    TrainName
                );
            }
        }
    }

    /// <summary>
    /// Runs the registered OnCompleted hooks, then the train's own override, and puts back a
    /// withheld output afterwards.
    /// </summary>
    private async Task ReportCompletion(TOut output, string? withheld)
    {
        Metadata.AssertLoaded();
        LifecycleHookRunner.AssertLoaded();

        try
        {
            // Not the caller's token. A caller that cancelled while the work finished anyway still
            // gets Completed recorded (effect/0005), so the matching event has to survive too.
            await LifecycleHookRunner
                .OnCompleted(Metadata, CancellationToken.None)
                .ConfigureAwait(false);

            try
            {
                // The train's own override keeps the caller's token; see the OnCancelled branch.
                await OnCompleted(Metadata, CancellationToken).ConfigureAwait(false);
            }
            catch (Exception hookEx)
            {
                Logger?.LogError(
                    hookEx,
                    "Train-level OnCompleted hook threw for train ({TrainName}).",
                    TrainName
                );
            }
        }
        finally
        {
            if (OutputWithheldFromHooks)
            {
                Metadata.Output = withheld;
                Metadata.SetOutputObject(output);
            }
        }
    }

    // Whether this train's class withholds its output from the lifecycle hooks.
    private bool OutputWithheldFromHooks =>
        GetType().IsDefined(typeof(OutputWithheldFromLifecycleHooksAttribute), inherit: true);

    #region Checkpoints

    /// <summary>
    /// This class's declared chain and hash, as the host's startup check read it, or read once for
    /// the process when nothing did; null when it cannot be read (a run of it then neither takes nor
    /// resumes from a checkpoint). Read on a fresh instance, never on this one: this one may be
    /// running its chain, and a junction of it reading its state while it is declared would throw.
    /// </summary>
    private DeclaredChains.Declared? Declared() =>
        DeclaredChains.For(
            GetType(),
            typeof(TIn),
            typeof(TOut),
            DeclareOnAFreshInstance,
            e =>
                Logger?.LogWarning(
                    e,
                    "The chain of train ({TrainName}) could not be read, so this run takes no "
                        + "checkpoint and does not resume; the next run reads it again.",
                    TrainName
                )
        );

    /// <summary>
    /// The chain this class declares, read on an instance built for the purpose in a scope of its
    /// own, so the running instance's <c>Junctions()</c> is called once per run.
    /// </summary>
    private ChainRecorder DeclareOnAFreshInstance()
    {
        ServiceProvider.AssertLoaded();

        using var scope = (
            ServiceProvider.GetService(
                typeof(Microsoft.Extensions.DependencyInjection.IServiceScopeFactory)
            ) as Microsoft.Extensions.DependencyInjection.IServiceScopeFactory
        )?.CreateScope();
        var services = scope?.ServiceProvider ?? ServiceProvider;

        var fresh =
            (ServiceTrain<TIn, TOut>)
                Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance(
                    services,
                    GetType()
                );
        services.InjectProperties(fresh);
        fresh.ServiceProvider ??= services;

        return fresh.DeclaredChain();
    }

    /// <summary>
    /// The resume this run starts with, when it names a run to resume: the checkpoints of that
    /// run and those it resumed, checked against this chain, once the run it names is shown to be
    /// one this run may carry on: a run of the same train, on the same input, that failed or was
    /// cancelled, that no resume has already completed, and that no other resume of it is running.
    /// </summary>
    /// <remarks>
    /// A resume that cannot be honoured is refused. An operator's resume (one queued by
    /// <c>resumeExecution</c>, which belongs to no manifest) fails the run with the refusal, as a
    /// <see cref="ResumeRefusedException"/>, because the operator asked to carry on, not to start
    /// again. A manifest's retry or a dead letter's requeue logs the refusal and runs from the
    /// top, as a retry always did. See Trax.Docs/adr/0047.
    /// </remarks>
    private async Task<ResumePlan?> BeginResume(TIn input)
    {
        Metadata.AssertLoaded();
        ServiceProvider.AssertLoaded();

        if (Metadata.ResumeFrom is not { } from)
            return null;

        var operatorAsked = Metadata.ManifestId is null;

        ResumePlan? Refuse(string code, string reason) =>
            RefuseResume(operatorAsked, from, code, reason);

        if (
            ServiceProvider.GetService(typeof(ICheckpointRows)) is not ICheckpointRows rows
            || Declared() is not { } declared
        )
            return Refuse(
                ResumeRefusals.NoCheckpoint,
                "this host stores no checkpoints, or cannot read the train's chain."
            );

        if (
            ResumeSources.Refusal(
                from,
                Metadata.Id,
                await rows.Source(from, CancellationToken).ConfigureAwait(false),
                Metadata.Name,
                Metadata.Input,
                input,
                typeof(TIn)
            ) is
            { } refused
        )
            return Refuse(refused.Code, refused.Reason);

        var lineage = await rows.Lineage(from, CancellationToken).ConfigureAwait(false);
        var (verdict, plan) = await ResumePlanner
            .Plan(
                declared.Chain,
                declared.Hash,
                typeof(TIn),
                typeof(TOut),
                ServiceProvider.GetService(
                    typeof(Microsoft.Extensions.DependencyInjection.IServiceProviderIsService)
                ) as Microsoft.Extensions.DependencyInjection.IServiceProviderIsService,
                lineage,
                Metadata.ResumeAt,
                rows.States,
                CancellationToken
            )
            .ConfigureAwait(false);

        return plan ?? Refuse(verdict.Code.NotNull(), verdict.Reason.NotNull());
    }

    /// <summary>
    /// Refuses a resume: fails an operator's resume with a <see cref="ResumeRefusedException"/>,
    /// and logs any other one, which then runs from the top.
    /// </summary>
    private ResumePlan? RefuseResume(bool operatorAsked, long from, string code, string reason)
    {
        Metadata.AssertLoaded();

        if (operatorAsked)
        {
            var refusal = new ResumeRefusedException(
                code,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Run {ExternalId} of train '{TrainName}' was queued to resume run {from}, but "
                )
                    + $"it cannot: {reason} It is failed rather than run from the top, because a "
                    + "resume was asked for, not a fresh run."
            );
            refusal.Data["TrainExceptionData"] = new TrainExceptionData
            {
                TrainName = Metadata.Name,
                TrainExternalId = ExternalId,
                Type = nameof(ResumeRefusedException),
                Junction = "Resume",
                Message = refusal.Message,
                FailureClass = FailureClass.Permanent,
            };
            throw refusal;
        }

        Logger?.LogWarning(
            "Run ({ExternalId}) of ({TrainName}) cannot resume run ({From}) and runs from the "
                + "top: {Reason}",
            ExternalId,
            TrainName,
            from,
            reason
        );
        return null;
    }

    /// <summary>
    /// Deletes a completed run's checkpoints: nothing may resume it. A failure is logged, and
    /// metadata cleanup deletes them with the run later.
    /// </summary>
    private async Task ForgetCheckpoints()
    {
        Metadata.AssertLoaded();
        ServiceProvider.AssertLoaded();

        if (
            Metadata.Id <= 0
            || ServiceProvider.GetService(typeof(ICheckpointRows)) is not ICheckpointRows rows
        )
            return;

        try
        {
            await rows.DeleteFor(Metadata.Id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Logger?.LogWarning(
                e,
                "The checkpoints of completed run ({ExternalId}) of ({TrainName}) could not be "
                    + "deleted; metadata cleanup deletes them with the run.",
                ExternalId,
                TrainName
            );
        }
    }

    #endregion

    /// <summary>
    /// Prepares the recording of this run's decisions, when the host records them.
    /// </summary>
    /// <remarks>
    /// A run queued to replay an earlier run's decisions cannot honour that on a host that records
    /// none, so it fails, classified permanent, instead of asking afresh, unless it is a manifest's
    /// retry: that asks afresh, with a warning, and is marked <see cref="Trax.Effect.Models.Metadata.Metadata.ReplayAbandoned"/>.
    /// See Trax.Docs/adr/0041.
    /// </remarks>
    private async Task<DecisionRun?> BeginDecisions()
    {
        Metadata.AssertLoaded();

        // A run refuses to start when an observer registered after AddTrax would keep Trax's own
        // from being told about its decisions: decision recording would not record them, and
        // junction events would not withhold the steps of a track whose answer is withheld.
        if (
            ServiceProvider?.GetService(typeof(DecisionObserverCheck))
            is DecisionObserverCheck check
        )
        {
            try
            {
                await check.ThrowIfReplacedAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException e)
            {
                throw DecisionRun.Classified(
                    e,
                    Metadata.Name,
                    Metadata.ExternalId,
                    FailureClass.Permanent
                );
            }
        }

        if (
            ServiceProvider?.GetService(typeof(IDecisionRunRecorder))
            is IDecisionRunRecorder recorder
        )
            return await recorder
                .Begin(Metadata, GetType(), CancellationToken)
                .ConfigureAwait(false);

        if (Metadata.ReplayDecisionsOf is not null)
        {
            const string why =
                "this host does not record decisions (AddDecisionRecording), so it has none to replay";

            // A manifest's retry was queued by the scheduler, not by someone who asked for the
            // original's decisions, so it asks afresh rather than failing the retry.
            if (Metadata.ManifestId is null)
                throw DecisionRun.Unreplayable(Metadata, why);

            Logger?.LogWarning(
                "Retry {RunId} of train ({TrainName}) asks its questions afresh instead of replaying "
                    + "the decisions of run {Source}, because {Reason}.",
                Metadata.ExternalId,
                TrainName,
                Metadata.ReplayDecisionsOf,
                why
            );
        }

        return null;
    }

    /// <summary>
    /// Persists the run's first row, carrying its input.
    /// </summary>
    /// <remarks>
    /// When the store refuses the row for its input, the row is written again with the input
    /// replaced by a placeholder, so the run still has a row that the reaper and a pre-created
    /// row's owner can see move; the input the train runs with is untouched. Any other failure
    /// propagates, and so does the refusal when the second write fails too.
    /// </remarks>
    private async Task SaveStart()
    {
        EffectRunner.AssertLoaded();
        Metadata.AssertLoaded();

        try
        {
            await EffectRunner.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception contentEx) when (IsStoreContentRefusal(contentEx))
        {
            Logger?.LogError(
                contentEx,
                "The store refused the input of train ({TrainName}); recording the run without it.",
                TrainName
            );

            Metadata.DropInputContent();

            try
            {
                await EffectRunner.SaveChanges(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception stateEx)
            {
                Logger?.LogError(
                    stateEx,
                    "Could not record the start of train ({TrainName}) without its input either.",
                    TrainName
                );
                ExceptionDispatchInfo.Capture(contentEx).Throw();
            }
        }
    }

    /// <summary>
    /// Persists the train's terminal state.
    /// </summary>
    /// <returns>
    /// The content that was replaced by placeholders when the store refused it, so the hooks can
    /// be shown what happened; <see langword="null"/> when the row was written in full.
    /// </returns>
    /// <remarks>
    /// Deliberately not given the caller's token. That token is cancelled in exactly the case
    /// this write exists to record, so handing it over would abandon the row at
    /// <c>InProgress</c> with no <c>EndTime</c> — an execution that finished but cannot say how,
    /// and one a scheduler's stale-in-progress reaper later rewrites to <c>Failed</c> whatever
    /// actually happened. The outcome is the audit record of the work, not part of the work the
    /// caller is entitled to cancel.
    ///
    /// A store can refuse the row for what it carries: Postgres refuses characters it cannot
    /// store, for one. The state and end time are what the scheduler, the reaper and a manifest's
    /// retries act on, so when the store says it refused the content, with
    /// <see cref="StoreRefusedContentException"/>, the outcome is written again without the
    /// output and the failure's text, and only if that fails too does the first error propagate.
    /// Any other failure, from the store or from another provider, propagates as it is: the
    /// store may already have saved the full row, and a second write would replace it with
    /// placeholders.
    /// </remarks>
    private async Task<UnrecordedContent?> SaveOutcome()
    {
        EffectRunner.AssertLoaded();
        Metadata.AssertLoaded();

        try
        {
            await EffectRunner.SaveChanges(CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        catch (Exception contentEx) when (IsStoreContentRefusal(contentEx))
        {
            Logger?.LogError(
                contentEx,
                "Could not record the outcome of train ({TrainName}) with its output and failure detail; recording its state without them.",
                TrainName
            );

            var unrecorded = UnrecordedContent.Capture(Metadata);

            // Without the object, the parameter effect cannot serialize the output again over
            // the placeholder. It is put back for the hooks and TrainOutput.
            var outputObject = Metadata.GetOutputObject();
            Metadata.SetOutputObject(value: null);
            unrecorded.Drop(Metadata);

            try
            {
                await EffectRunner.SaveChanges(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception stateEx)
            {
                Logger?.LogError(
                    stateEx,
                    "Could not record the state of train ({TrainName}) either.",
                    TrainName
                );
                ExceptionDispatchInfo.Capture(contentEx).Throw();
            }
            finally
            {
                Metadata.SetOutputObject(outputObject);
            }

            return unrecorded;
        }
    }

    /// <summary>
    /// Whether a save failed because the store refused the row's content. The effect runner
    /// calls every provider and aggregates their failures, so the refusal may be one of several.
    /// </summary>
    private static bool IsStoreContentRefusal(Exception exception) =>
        exception switch
        {
            StoreRefusedContentException => true,
            AggregateException aggregate => aggregate
                .Flatten()
                .InnerExceptions.Any(e => e is StoreRefusedContentException),
            _ => false,
        };

    /// <summary>
    /// The outcome content a store refused, kept so the hooks see it and the tracked row can be
    /// put back to what was stored once they have run.
    /// </summary>
    private sealed record UnrecordedContent(
        string? Output,
        string? FailureReason,
        string? StackTrace
    )
    {
        public static UnrecordedContent Capture(Metadata metadata) =>
            new(metadata.Output, metadata.FailureReason, metadata.StackTrace);

        public void Restore(Metadata metadata) =>
            metadata.RestoreOutcomeContent(Output, FailureReason, StackTrace);

        public void Drop(Metadata metadata) => metadata.DropOutcomeContent();
    }

    /// <summary>
    /// Drops the previous run's row so the next run creates its own. The external id identifies a
    /// run, so it is replaced too unless the caller already set a new one for this run.
    /// </summary>
    private void ForgetPreviousRun()
    {
        if (string.Equals(ExternalId, Metadata.NotNull().ExternalId, StringComparison.Ordinal))
            ExternalId = Guid.NewGuid().ToString("N");

        Metadata = null;
    }

    // Set by the overloads that take a pre-created row, and consumed by the Run they call, so that
    // run uses the caller's row instead of starting a fresh one.
    private bool _metadataSuppliedForRun;

    /// <summary>
    /// Runs the train against a metadata row the caller already created, instead of creating one. The row must be
    /// <c>Pending</c>; it is tracked, moved to <c>InProgress</c> and then finished exactly as
    /// <see cref="Run(TIn, CancellationToken)"/> finishes its own row. Used by the mediator and scheduler, which
    /// create the row before dispatch. Runs with the train's current <c>CancellationToken</c>; use the overload
    /// that takes a token to supply one.
    /// </summary>
    /// <param name="input">The train input.</param>
    /// <param name="metadata">The pre-created row for this run.</param>
    /// <returns>The train's output.</returns>
    /// <exception cref="TrainException"><paramref name="metadata"/> is not <c>Pending</c>.</exception>
    public async Task<TOut> Run(TIn input, Metadata metadata)
    {
        await this.InitializeServiceTrain(metadata).ConfigureAwait(false);
        _metadataSuppliedForRun = true;
        return await Run(input, CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes the train with the given input, pre-created metadata, and cancellation support.
    /// </summary>
    public async Task<TOut> Run(TIn input, Metadata metadata, CancellationToken cancellationToken)
    {
        CancellationToken = cancellationToken;
        await this.InitializeServiceTrain(metadata).ConfigureAwait(false);
        _metadataSuppliedForRun = true;
        return await Run(input, CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Supplies the container alongside the train, so junctions named by the chain resolve
    /// through dependency injection rather than needing a parameterless constructor. Sealed with
    /// <c>Run</c>: the monad is what the chain runs on, so a service train does not replace it.
    /// </summary>
    protected sealed override Monad<TIn, TOut> NewMonad()
    {
        // RunEither starts the junctions without Run, so the confinement is checked here as well.
        // Reading the chain runs none of them.
        if (!IsDeclaringChain)
            RefuseOutsideItsHost();

        // Its inline steps run as effect junctions, recorded as a junction class is.
        BoundJunctions = EffectJunction.BoundEffectJunctions.Instance;

        // A train run without a container (reading its declared chain, say) gets the monad a
        // plain train gets.
        return ServiceProvider is { } services
            ? new(this, services, CancellationToken)
            : new(this, CancellationToken);
    }

    /// <summary>
    /// Refuses to go on when the train's class, or a class it derives from, carries a
    /// <see cref="TraxConfinedAttribute"/> whose host service this process has not registered. A
    /// train with no container is refused too.
    /// </summary>
    /// <exception cref="TrainException">The train is confined to a host this process is not.</exception>
    private void RefuseOutsideItsHost()
    {
        foreach (var confined in TrainConfinement.Of(GetType()))
            if (ServiceProvider?.GetService(confined.Host) is null)
                throw new TrainException(confined.Refusal(GetType()));
    }

    /// <summary>
    /// Releases the run: clears the in-memory input and output objects, disposes the effect, junction effect and
    /// lifecycle hook runners (which dispose their providers and hooks) and the metadata, and drops the logger
    /// and service provider. The instance cannot run again afterwards.
    /// </summary>
    public void Dispose()
    {
        if (Metadata != null)
        {
            Metadata.SetInputObject(value: null);
            Metadata.SetOutputObject(value: null);
        }

        EffectRunner?.Dispose();
        JunctionEffectRunner?.Dispose();
        LifecycleHookRunner?.Dispose();
        Metadata?.Dispose();

        Logger = null;
        ServiceProvider = null;
    }
}
