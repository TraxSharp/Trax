---
title: Glossary
description: "Definitions of the names Trax uses for trains, effects, the mediator, scheduling, the API, state machines and deploys, each with the namespace that holds it."
type: reference
area: general
nav_order: 4
---

# Glossary

The names Trax uses, in the code and in these pages. Where a term has a familiar equivalent, its entry starts with it (*Roughly:*); the rest of the entry is the exact meaning. Each entry says where the type lives; [Packages](/docs/reference/packages) says which package to install for it. Each term is a heading, so a link can name it, as the operations console's help links do: `/docs/reference/glossary#manifest-group`.

## The railway words

![The railway picture. Stations Cart, Address, Payment, Placing and Placed sit on a track. A signal stands before Placing. The PlaceOrder train has left Placing and passes junctions on its way to Placed. Stations are states, tracks are moves, signals are guards, trains are the work, junctions are its steps.](/docs-images/railway.svg)

Trax uses railway words, and the picture holds:

- **Stations are states**: where the process waits for someone to act.
- **Tracks are moves**: the only ways from one station to the next. There is no track from Cart
  straight to Placed.
- **Signals are guards**: checks a move must pass before it is allowed.
- **Trains are the work**, such as reserving stock or taking a payment. A train never waits: it
  leaves a station and runs without stopping to the next one. Not every move needs a train; here
  only Placing starts one.
- **Junctions are steps**: the points a train passes on its way. If you know railways, note that
  in Trax a junction is a step on a train's route, not a place where tracks split.

You lay the stations, the track and the signals, and you build the trains and their junctions. Trax
runs the railway: it keeps every process at exactly one station, lets nothing past a signal that
says no, and dispatches the trains.

## Trains and junctions

### Train

*Roughly:* a workflow, or one use case.

`Train<TIn, TOut>` in `Trax.Core.Train`. A class that takes one input, runs the chain its `Junctions()` method declares, and returns either the output or the exception that stopped it. See [Trains and Junctions](/docs/core/trains-and-junctions).

### ServiceTrain

*Roughly:* a workflow whose every run is recorded.

`ServiceTrain<TIn, TOut>` in `Trax.Effect.Services.ServiceTrain`. A train that records each run as a **Metadata** row and runs the registered **effects** around it. It implements `IServiceTrain<TIn, TOut>`, and its `Run` is sealed, so what runs is always the declared chain. The base class for trains the mediator, scheduler and API can run.

### Route

`IRoute<TIn, TOut>` in `Trax.Core.Route`: anything with `Run(input, cancellationToken)` that produces an output or fails. Every train is a route. `AddScopedTraxRoute<IMyTrain, MyTrain>()` registers a train under its interface.

### Junction

*Roughly:* one step of a workflow.

`Junction<TIn, TOut>` in `Trax.Core.Junction`. One step of a chain: its `Run(TIn)` returns `Task<TOut>`. Trax builds a junction through its single public constructor, taking each argument from **Memory** first and the DI container second.

### EffectJunction

`EffectJunction<TIn, TOut>` in `Trax.Effect.Services.EffectJunction`. A junction whose runs the junction effects (the junction logger, junction progress) can see. It works only inside a ServiceTrain and throws a `TrainException` in any other train.

### Chain

*Roughly:* the steps, in order.

The sequence of junctions a train declares in `Junctions()`, written with `Chain<TJunction>()`, `ShortCircuit<TJunction>()` and `Resolve()`. See [Building Chains](/docs/core/building-chains).

### Chain verification

The check `AddMediator` registers: at host startup it replays every registered train's chain and refuses to start when one cannot run, naming the train, the step and the missing type. See [Troubleshooting](/docs/cross-cutting/troubleshooting).

### Memory

*Roughly:* the values a run has so far, looked up by type.

The values a running train holds, keyed by type. It starts with the train's input, and each junction's output is added to it. A junction's input, and each constructor argument Memory can supply, is taken from it by type. See [Memory](/docs/core/memory).

### Right track / left track

*Roughly:* the success path and the failure path.

A chain's two outcomes, as Trax.Core's `Either<Exception, T>`. Right carries the value on to the next junction; left carries the exception past every remaining junction to the train's result.

### Checkpoint

*Roughly:* a save point a later run resumes from.

`Checkpoint<TState>()` in a chain: stores a state the chain declares, so a later run of the same input resumes after it instead of running every step before it again. See [Checkpoint](/docs/sdk-reference/train-methods/checkpoint).

### Decider

*Roughly:* whatever answers a branching question: a rule, a lookup, a model.

`IDecider` in `Trax.Core.Decisions`: what answers a train's typed questions (`Decide`) about a value in Memory, such as a model. With decision recording on, each answer is stored, and a requeued run replays it rather than asking again. See [Decisions](/docs/core/decisions).

### ShortCircuit

*Roughly:* an early return.

A chain step that ends the train early with its output when it succeeds, and lets the chain continue when it throws. See [ShortCircuit](/docs/sdk-reference/train-methods/short-circuit).

## Effects and recording

### Effect

*Roughly:* middleware around every run.

Something that runs alongside every ServiceTrain run without being part of its chain. An effect provider (`IEffectProvider` in `Trax.Effect.Services.EffectProvider`) tracks the run's models and persists them when the train saves. Effects are added on the `AddEffects` builder: a data provider, `AddJson()`, `SaveTrainParameters()`. See [Effect Providers](/docs/effect/effect-providers).

### Junction effect

An effect that runs before and after each EffectJunction rather than around the whole train: `AddJunctionLogger()` and `AddJunctionProgress()`.

### Data provider

The effect that stores runs: `UsePostgres(...)`, `UseSqlite(...)` or `UseInMemory()`, one package each. The scheduler, junction progress and state machines refuse to start without one.

### Metadata

*Roughly:* the record of one run.

`Metadata` in `Trax.Effect.Models.Metadata`, a row of `trax.metadata`. One per ServiceTrain run: the train's name, its `TrainState` (`Pending`, `InProgress`, `Completed`, `Failed`, `Cancelled`), start and end times, input and output when `SaveTrainParameters()` stores them, and on failure the junction, exception, reason and stack trace. `ParentId` links a run to the run that started it. See [Metadata](/docs/effect/metadata).

### Run

One execution of a ServiceTrain, from its input to its output or the failure that stopped it, stored as one **Metadata** row. The operations console and the GraphQL `operations` fields call it a run; a retry or a requeue is a new run, never a change to an old one. See [Metadata](/docs/effect/metadata).

### ExternalId

A string id meant for use outside the database. On a **Manifest** it is the stable name the scheduling APIs key on: scheduling the same ExternalId again updates that manifest instead of adding one. On a **Metadata** row it is typically a GUID by which other systems refer to the run.

### Lifecycle hook

An `ITrainLifecycleHook`, registered with `AddLifecycleHook`. Trax calls its `OnStarted`, `OnCompleted`, `OnFailed`, `OnCancelled` and `OnStateChanged` as a run changes state, each optional; an exception it throws is logged and never fails the train. See [AddLifecycleHook](/docs/sdk-reference/configuration/add-lifecycle-hook).

### Broadcaster

`UseBroadcaster(...)`: publishes train lifecycle events to other processes through a transport such as RabbitMQ, or to browsers through SignalR. See [Broadcaster Sinks](/docs/effect/broadcaster-sinks).

### Log

A row of `trax.log`: one `ILogger` message captured by `AddDataContextLogging`. See [Debugging with the Log Table](/docs/effect/debug-across-processes-with-the-log-table).

### Host heartbeat

`HostHeartbeat` in `Trax.Effect.Models.HostHeartbeat`, a row of `trax.host_heartbeat`. Every process with a data provider writes one when it starts and every 15 seconds after, whether or not it has work, so an idle host can be told from a dead one: its name, environment and instance id, its Trax version, and whether it runs the dispatcher, the manifest manager and local workers. A row is deleted a day after its last beat. The console's System > Hosts page and the GraphQL `hosts` query read it. See [Host tracking](/docs/sdk-reference/configuration/host-tracking#heartbeat).

## The mediator

### Mediator

*Roughly:* a dispatcher from an input type to the train that handles it.

What `AddMediator(...)` registers: it discovers the trains in the assemblies you name, so callers can run a train without referencing its class. See [Mediator](/docs/mediator).

### TrainBus

`ITrainBus` in `Trax.Mediator.Services.TrainBus`. `RunAsync<TOut>(input)` finds the train registered for the input's type and runs it. When none is registered it throws `NoTrainForInputException`. See [TrainBus](/docs/sdk-reference/mediator-api/i-train-bus).

## Scheduling

### Manifest

*Roughly:* a saved schedule entry, like one line of a crontab.

`Manifest` in `Trax.Effect.Models.Manifest`, a row of `trax.manifest`. A job definition: which train to run, the input to run it with, when (cron, interval, once, after a parent manifest succeeds, or only when triggered), and its retry and timeout policy. Each run of a manifest creates a Metadata row. See [Scheduling](/docs/scheduler).

### IManifestProperties

The marker interface in `Trax.Effect.Models.Manifest` (package `Trax.Effect`, not `Trax.Scheduler`) that a scheduled train's input type implements, so the scheduler can store the input on the manifest and rebuild it for each run. The type must round-trip through `System.Text.Json`.

### Manifest group

*Roughly:* a concurrency pool for scheduled jobs.

A row of `trax.manifest_group`: settings shared by the manifests in it, `MaxActiveJobs` (how many may run at once), `Priority` (dispatch order between groups) and `IsEnabled`. See [Concurrency](/docs/scheduler/concurrency).

### Work queue

*Roughly:* runs waiting to start.

`trax.work_queue`: runs that have been asked for but not yet dispatched. Every source of a run (a due manifest, a trigger, a dashboard re-run) adds an entry, and the job dispatcher takes entries from it. An entry is `Queued`, `Dispatched` or `Cancelled`.

### Background job

A row of `trax.background_job`: a dispatched run waiting for a local worker, which claims the row, runs the train and deletes the row.

### Dead letter

A row of `trax.dead_letter`, created when a manifest's failed runs exceed its `MaxRetries`. It waits as `AwaitingIntervention` until an operator retries it (`Retried`) or acknowledges it (`Acknowledged`). See [Dead Letters](/docs/scheduler/dead-letters-and-cleanup).

### Bulk operation

One action (cancel, requeue, acknowledge, queue, enable or disable) applied to every row a list's filter matched when it started, run in batches on the server, with a count of what took and why each id that did not was refused. Started with `startBulkOperation`, from the operations console's batch bar or GraphQL. See [Bulk operations](/docs/dashboard/bulk-operations).

### Manifest manager

The scheduler's own train that runs each cycle: it cancels timed-out jobs, reaps stale and failed runs into dead letters, and turns due manifests into work queue entries. See [Manifest Manager](/docs/scheduler/admin-trains/manifest-manager).

### Job dispatcher

The scheduler's own train that takes queued work queue entries, applies the global and per-group limits, and hands each one to a job submitter. See [Job Dispatcher](/docs/scheduler/admin-trains/job-dispatcher).

### Job runner

The scheduler's own train that runs one dispatched job: it loads the job's Metadata and manifest, then runs the train through the TrainBus. See [Job Runner](/docs/scheduler/admin-trains/job-runner).

### Local worker / remote worker

Where a dispatched job runs. Local workers are threads in the scheduler's own process, the default with Postgres or SQLite. Remote workers are other processes reached over HTTP, SQS or AWS Lambda. See [Remote Execution](/docs/scheduler/remote-execution).

### Job submitter

`IJobSubmitter` in `Trax.Scheduler.Services.JobSubmitter`: what the job dispatcher hands a run to. `PostgresJobSubmitter` writes it to `trax.background_job` for local workers or `AddTraxWorker` processes; the remote submitters post it over HTTP, SQS or AWS Lambda.

### Sandbox

*Roughly:* a throwaway VM for one run of untrusted work.

A train marked `[TraxSandbox]` (`TraxSandboxAttribute` in `Trax.Scheduler.Services.Sandbox`) runs in a fresh, short-lived sandbox per run, with no network and no credentials: a Kata microVM on a cluster, gVisor under podman on one host. The sandbox launcher is the one process that starts sandboxes; a hub hands it the input through `ITraxSandbox` and gets the output back once the sandbox exits. Outside a sandbox the train refuses to run. See [Run a train in a sandbox](/docs/scheduler/run-a-train-in-a-sandbox).

### Dependent train

*Roughly:* a job that runs after another one succeeds.

A manifest with `ScheduleType.Dependent`: rather than running on a timer, it runs after its parent manifest's latest success. See [Dependent Trains](/docs/scheduler/dependent-trains).

## API and state machines

### Query model

An EF entity marked `[TraxQueryModel]` (in `Trax.Effect.Attributes`), which `AddTraxGraphQL` serves as a filterable, paged query under `discover`. See [Query models](/docs/sdk-reference/graphql-api/query-models).

### TraxPrincipal

`TraxPrincipal` in `Trax.Api.Auth`: the authenticated caller as Trax sees it, with a scheme-qualified id such as `TraxApiKey:alice`, its roles and its claims. See [TraxPrincipal](/docs/sdk-reference/api-auth/trax-principal).

### State machine

*Roughly:* a long-lived record that moves between named states.

A process the server holds in exactly one state at a time: its states, its moves (triggers in the API), who may make each and the guards each must pass, and a context record. It is written in one of two ways: as [scenarios](#scenario) and a [lexicon](#lexicon), from which `trax machine from-gherkin` derives it, or as a C# class deriving `Machine<TState, TTrigger>` in `Trax.StateMachine.Persistence`. Either way it is stored as a language-neutral snapshot that the C# engine and its TypeScript twin both read. See [State Machines](/docs/statemachine).

### Move

*Roughly:* an action a client asks for, which the server may refuse.

What a client sends to a state machine, such as sending a return or placing an order. The API and the C# builder call it a trigger (`On(CheckoutTrigger.PlaceOrder)`, `Trigger:` in a lexicon). A client sends the move, never the new state, and the server answers with the new state or a typed error such as `NO_TRANSITION`, `FORBIDDEN` or `GUARD_FAILED`. See [Result codes](/docs/sdk-reference/statemachine-api/result-codes).

### Guard

*Roughly:* a validation rule on a move.

A check a move must pass, with the message the caller gets when it fails. In a lexicon it is a `Guard:` line with the phrases that set it up either way, and its message comes from the scenario that shows it failing; in C# it is a `When` with its `Because`. A failed guard changes nothing and returns `GUARD_FAILED` with the message. See [Rules](/docs/sdk-reference/statemachine-api/rules).

### Scenario

*Roughly:* an acceptance test written in plain English.

One Given/When/Then example of what happens, in a [feature file](#feature-file): who is involved and what state things are in, what someone does, and what follows. Trax reads a machine's states, moves, guards, access and views from its scenarios, and runs the same scenarios as the machine's tests. See [Write machines as features](/docs/statemachine/write-machines-as-features) and [Feature files](/docs/reference/feature-files).

### Feature file

*Roughly:* a Gherkin `.feature` file.

A `.feature` file in a features directory, holding the scenarios about one part of the app under a `Feature:` line. The directory's [lexicon](#lexicon) says what their words mean. See [Feature files](/docs/reference/feature-files).

### Lexicon

*Roughly:* the dictionary for a folder of feature files.

A `.lexicon` file beside a features directory that says what its words mean: who acts, the machines, their states, triggers, guards and trains, and the views. `trax machine from-gherkin` elaborates it, with the features, into each machine's IR and a derived `glossary.json`; `trax lexicon format` lays it out. Only the .NET tooling reads it; every engine reads the glossary. See [Lexicon](/docs/reference/lexicon).

### Run-once effect

*Roughly:* an idempotent side effect, the kind usually called "exactly-once".

An `ISnapshotEffect` bound to a transition with `RunsOnce<TEffect>()`, or any call made through `IdempotentEffect`. Trax records its result once per intent, and a retry, a second device or a repeated send replays that result instead of calling again. The call itself is at least once: if the process dies after the downstream system acted but before the receipt was recorded, the lease expires and the effect runs again under the same key. The effect passes that key to the system it calls, so the downstream system can tell it is a repeat. See [Effects](/docs/sdk-reference/statemachine-api/i-snapshot-effect#exactly-once-and-the-receipt).

## Deploying

### trax.deploy.json

The file `trax deploy` reads: the app's name, the host projects to deploy as services (with their counts, memory, CPUs and `egress`), the names of the settings and secrets every deployment must supply, and the **environments**. What each host needs beyond that (its database, its roles, its endpoints) is not in the file: trax runs each host once with `--trax-export-deploy` and reads what it reports. `trax deploy init` writes a first one. See [`trax.deploy.json`](/docs/reference/cli#traxdeployjson).

### Environment and target

An environment is one named deployment under `environments` in `trax.deploy.json`, such as `staging` or `production`, with its own settings, counts and profile. Its target is where it goes: `compose` (a compose stack for one host), `aws` (CloudFormation stacks on ECS) or `kubernetes` (a namespace of a cluster, EKS among them, or one host under podman). `trax deploy --env <name>` deploys one environment to its target. See [Deploy a Trax app](/docs/reference/deploy-a-trax-app).

### Drain

*Roughly:* a pause on new work, so the hosts can be replaced.

`Drain` in `Trax.Effect.Models.Drain`, the one row of `trax.drain`. While it holds, every host sharing the database stops starting work: the job dispatcher dispatches nothing, the manifest manager queues no scheduled run and no worker claims a job, while what is already running carries on. `trax deploy` sets it (`--trax-drain`) before it replaces the hosts and ends it (`--trax-resume`) after; an operator can set and end one from the console or the API. A drain whose time has passed holds no longer. See [Drain before a deploy](/docs/reference/drain-before-a-deploy) and [TraxDrain](/docs/sdk-reference/configuration/trax-drain).

### Egress

The domains a deployed service may reach, listed as `egress` on the service in `trax.deploy.json`. A service that names it reaches those, its deployment's own database and broker, and nothing else; one that does not is left open. It is held by [the egress image](/docs/reference/egress-image), run beside the service on compose and Kubernetes; the aws target refuses it. See [Egress](/docs/reference/cli#egress).
