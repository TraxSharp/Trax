---
name: trax-add-effects
description: Use when choosing what a Trax run records or does beyond its result, or when a run's record is missing something. Covers the effect providers and what each adds (UsePostgres/UseSqlite/UseInMemory, RecordRuns, SaveTrainParameters, AddJson, AddJunctionLogger, AddJunctionProgress, AddDataContextLogging), their order on the AddEffects builder and TraxEffectBuilderWithData, lifecycle hooks (ITrainLifecycleHook, AddLifecycleHook, per-train OnCompleted/OnFailed overrides) and how they run, IFailureClassifier and FailureClass, host labels, checking a run is still live before a side effect, and reading a run's record in trax.metadata and trax.log (null Input or Output, an empty log table, a cancel that never stops a run, names that match nothing).
metadata:
  internal: true
---

# Add effects to a Trax run

A `ServiceTrain` run does its work in junctions; everything around the work (the row in `trax.metadata`, its input
and output, junction logs, progress, cancellation checks, your own reactions to the outcome) is an **effect**,
registered once on the `AddEffects` builder and applied to every run. Almost every effect is opt-in: a host with only
a data provider records state and timing, and nothing else.
[Choose effect providers](https://traxsharp.net/docs/effect/effect-providers) lists them.

## Decide first

Most hosts want the whole record: `RecordRuns()` after the data provider is `SaveTrainParameters()`,
`AddJunctionLogger()`, `AddJunctionProgress()`, `AddDecisionRecording()` and `AddJunctionEvents()`, in that order,
with their defaults. `RecordRuns(junctionData: true)` also logs each junction's output; leave it off when an output
can hold what the run's input and output do not
([RecordRuns](https://traxsharp.net/docs/sdk-reference/configuration/record-runs)):

```csharp compile
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;

services.AddTrax(trax => trax.AddEffects(effects => effects.UsePostgres(connectionString).RecordRuns()));
```

Call the effects one at a time, below, only to leave one out or to configure one.

1. **What the record must hold.** Each column or table below stays empty until its call is made:

   | You want | Call | Without it |
   |---|---|---|
   | A row per run: state, timing, failure, host | `UsePostgres`, `UseSqlite` or `UseInMemory` | No record at all. `TrainMetadataId` is `0`. |
   | The run's input and output on its row | `SaveTrainParameters()` | `Input` and `Output` are null, and the console cannot requeue the run |
   | The host's log lines in `trax.log` | `AddDataContextLogging()` | The table stays empty |
   | A log entry per junction | `AddJunctionLogger()` | Nothing per junction |
   | The running junction on the console, and a cancel that reaches a run on another host | `AddJunctionProgress()` | A cancel from the console or `CancelAsync` stops a run only on the host that holds its token |
   | Each step in `trax.junction_run` | `AddJunctionEvents()` ([Junction events](https://traxsharp.net/docs/effect/junction-events)) | No step rows or step events |
   | Each decision in `trax.decision` | `AddDecisionRecording()` ([Recording decisions](https://traxsharp.net/docs/effect/decisions#recording-decisions)) | No decision rows. A host that runs trains which ask a decider refuses to start without it. |
   | Run state as JSON logs, no database | `AddJson()` | Nothing |

   Host tracking (host name, environment, instance id) is on by default; add labels with `AddHostLabel` on the
   `AddTrax` builder ([Host tracking](https://traxsharp.net/docs/effect/host-tracking)).

2. **EffectJunction or Junction.** The junction logger, junction progress and the cancellation check run around
   `EffectJunction<TIn, TOut>` only. A train built from plain `Junction`s gets none of them, and a database cancel
   never stops it ([EffectJunction vs Junction](https://traxsharp.net/docs/core/trains-and-junctions#effectjunction-vs-junction)).

3. **Every train or one.** A concern every train shares (metrics, alerts, audit) is a registered hook. One train's
   follow-up is an override of `OnCompleted`, `OnFailed`, `OnCancelled` or `OnStarted` on that train
   ([Write a lifecycle hook](https://traxsharp.net/docs/effect/write-a-lifecycle-hook)).

## Steps

1. **Chain the effects in the right order.** The data provider returns `TraxEffectBuilderWithData`, and only that
   type has `AddDataContextLogging`, `AddDecisionRecording` and `AddJunctionEvents`. `AddLifecycleHook`, `AddEffect`
   and `AddJunctionEffect` return the plain `TraxEffectBuilder`, so they go **before** the provider. Called in the
   wrong place, a data-dependent call fails to compile with `Call UsePostgres(...), UseSqlite(...) or UseInMemory(...)
   before AddDataContextLogging(...).`

   ```csharp compile=effects
   using Trax.Effect.Data.Extensions;
   using Trax.Effect.Data.Postgres.Extensions;
   using Trax.Effect.Extensions;
   using Trax.Effect.JunctionProvider.Logging.Extensions;
   using Trax.Effect.JunctionProvider.Progress.Extensions;
   using Trax.Effect.Provider.Parameter.Extensions;

   services.AddTrax(trax => trax
       .AddEffects(effects => effects
           .AddLifecycleHook<FailureAlertHook>()   // returns TraxEffectBuilder: before the provider
           .UsePostgres(connectionString)
           .AddDataContextLogging()
           .SaveTrainParameters()
           .AddJunctionLogger()
           .AddJunctionProgress()
       )
   );
   ```

   `AddJunctionProgress()` with no data provider throws from `AddEffects`. In a full host, `AddMediator(...)` follows
   `AddEffects`.

2. **Keep sensitive or large parameters out.** `SaveTrainParameters(configure: p => ...)` takes `ExcludeInput<T>()`,
   `ExcludeOutput<T>()`, `SaveInputs`, `SaveOutputs` and `MaxParameterBytes` (1 MiB by default; past it the value is
   stored as `{"_truncated": true, ...}`). The input is written when the run starts, so even a run that never
   finishes keeps it ([SaveTrainParameters](https://traxsharp.net/docs/sdk-reference/configuration/save-train-parameters)).

3. **Write a hook that cannot hurt the run.**

   ```csharp compile=effects
   using Trax.Effect.Models.Metadata;
   using Trax.Effect.Services.TrainLifecycleHook;

   public interface IAlertChannel
   {
       Task PostAsync(string text, CancellationToken ct);
   }

   public sealed class FailureAlertHook(IAlertChannel alerts) : ITrainLifecycleHook
   {
       public async Task OnFailed(Metadata metadata, Exception exception, CancellationToken ct)
       {
           // Nothing cancels a registered hook's outcome event for you: bound the call yourself.
           using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
           timeout.CancelAfter(TimeSpan.FromSeconds(5));
           await alerts.PostAsync(
               $"{metadata.Name} failed ({metadata.FailureClass}): {exception.Message}",
               timeout.Token
           );
       }
   }
   ```

   How hooks run, from the source:

   - **Awaited, one after another, on the run's path.** A slow hook delays the caller of every run. Queue slow work
     and return.
   - **Their exceptions are logged and swallowed**, cancellation included. A hook never fails the run, and a broken
     hook fails quietly: read the log.
   - **Registered hooks get `CancellationToken.None`** for `OnCompleted`, `OnFailed` and `OnCancelled`, so reporting
     a cancellation is not cancelled by it. A train's own overrides get the run's token.
   - **Built per run from the run's scope**, so a scoped dependency (an `IDataContext`, your own context) is that
     run's. Registered hooks run before the train's overrides.
   - `metadata.GetInput<T>()` works in every event; `metadata.GetOutput<T>()` only in `OnCompleted`. Each returns
     `default` for another train's run, so a shared hook checks the type it cares about.

4. **Classify failures where they happen.** Register one `IFailureClassifier`
   (`services.AddSingleton<IFailureClassifier, MyClassifier>()`) that maps your remote systems' exceptions to
   `Transient`, `Conflict` or `Permanent`, and returns null otherwise. The answer is stored on the row as
   `failure_class` and readable in `OnFailed`. It is recorded, not acted on: a manifest's retries count the same
   whatever the class. A run on a remote worker is classified **on the worker**, so register the classifier there
   too ([Failure classification](https://traxsharp.net/docs/effect/failure-classification#remote-runs)).

5. **Check the run is still live before an irreversible side effect.** The stale-run reaper and startup recovery can
   mark a slow run `Failed` without telling it. A junction about to charge a card or call a partner re-reads its own
   row by `Metadata.TrainMetadataId` (an `EffectJunction` member) and refuses unless the state is `InProgress`:

   ```csharp fragment
   var state = await db.Metadatas
       .Where(m => m.Id == runId)          // runId = Metadata.TrainMetadataId, read inside Run
       .Select(m => m.TrainState)
       .FirstOrDefaultAsync();
   if (state != TrainState.InProgress)
       throw new TrainException("This run was already failed; refusing to send.");
   ```

   Use `TrainMetadataId`, not the external id: a dispatch retry leaves several rows with one external id
   ([Check the run is still live](https://traxsharp.net/docs/effect/check-the-run-is-still-live)).

## Reading a run's record

`trax.metadata` holds one row per run; `trax.log` holds log lines, each naming its run in `metadata_id`.
[Debug across processes with the log table](https://traxsharp.net/docs/effect/debug-across-processes-with-the-log-table)
has the queries. The traps:

- **Two naming conventions.** `metadata.name` is the train **interface**'s FullName
  (`MyApp.Trains.IPlaceOrderTrain`); `log.category` is the **class**'s FullName. Filtering either table by the other's
  name finds nothing ([Canonical train naming](https://traxsharp.net/docs/effect/architecture#canonical-train-naming)).
- **Log levels are lowercase enum labels.** `level = 'Error'` matches nothing; write `level >= 'error'`.
- **No timestamp on `trax.log`.** Order by `id`; take a run's time from its `trax.metadata` row.
- **`metadata_id = 0`** is a line written outside any run (startup, a hosted service's loop).
- **Deleted runs leave their log lines.** Metadata cleanup deletes rows (the scheduler's own polling runs among them)
  and there is no foreign key, so join with `left join` when you want every line.
- **The log is not the system of record.** The buffer holds 4096 entries and drops the oldest; SQL is never stored. An
  absent line proves nothing.
- **A nested train's row is not linked to its parent's**: `ParentId` is not set. Carry the parent's external id in
  the child's input to correlate them ([Metadata](https://traxsharp.net/docs/effect/metadata#nested-trains)).

```sql
-- one run's lines, in order
select l.id, l.level, l.category, l.message
from trax.log l
join trax.metadata m on m.id = l.metadata_id
where m.external_id = '<external-id>'
order by l.id;
```

## Known mistakes

- **Expecting `Input` and `Output` on the row** without `SaveTrainParameters()`, or rows in `trax.log` without
  `AddDataContextLogging()`. Both are opt-in.
- **`AddLifecycleHook` after the data provider, then `AddDataContextLogging`.** The chain is back to
  `TraxEffectBuilder` and the call does not compile. Move the hook first.
- **Treating a hook as fire-and-forget.** It is awaited on every run. An HTTP call with no timeout in `OnFailed` can
  hold the caller as long as the remote side does.
- **Throwing from a hook to stop a run.** It is logged and ignored. Refuse in a junction, or with `OnQueue` before
  the run is queued (`trax-write-a-train`).
- **Plain `Junction`s with `AddJunctionLogger` or `AddJunctionProgress`.** Neither runs; a console cancel lets the
  train run to the end. Use `EffectJunction` for steps that should be logged or cancellable.
- **Reading `Metadata` in a junction registered as a singleton.** Concurrent runs share the object and overwrite it.
  Read it inside `Run`, in a scoped or transient junction.
- **A classifier registered only on the API** while the trains run on workers. The workers' failures record
  `Unclassified`.
- **Acting on `FailureClass` and expecting the scheduler to.** It records the class; retry policy is still the
  manifest's `MaxRetries`.
- **Querying the log by train name.** `trax.log` has no train name column. Join through `metadata_id`, or match the
  class name in `category`.

## Read next

- [AddEffects](https://traxsharp.net/docs/sdk-reference/configuration/add-effects#traxeffectbuilderwithdata): which
  call extends which builder type.
- [AddLifecycleHook](https://traxsharp.net/docs/sdk-reference/configuration/add-lifecycle-hook): every event, what
  `metadata` carries in each, and hook factories.
- [How cancellation works](https://traxsharp.net/docs/cross-cutting/cancellation-tokens#stopping-a-run-from-outside):
  the token and the database flag.
- [Data persistence](https://traxsharp.net/docs/effect/effect-providers/data-persistence#datacontext-logging): the
  providers and `AddDataContextLogging`'s level and blacklist.
- Your app's own tables and migrations: `trax-own-your-data`. Events carried to other processes or browsers:
  `trax-broadcast-events`.
