---
authors: [Theauxm]
repos: [effect, scheduler, api, cli]
areas: [platform, data-model]
status: accepted
---

# A deploy drains every host through an expiring row in the database before it replaces them

Replacing a host fails what it is in the middle of, and a scheduler host that starts fails every run that was
InProgress before it started, on any host. So a deploy first drains: it sets one row, `trax.drain`, that every host
sharing the database honours by starting no new work, waits for what is busy to finish, and only then replaces the
hosts. The row lapses on its own, a schedule due meanwhile is an ordinary misfire, and the deploy reaches the database
from inside, through the app's own image, never through an endpoint.

## Status

**Accepted.** Decided with the user on 2026-11-16 (drain, wait up to a timeout, refuse or `--force`) and 2026-11-24
(the row expires, misfire policy, drain from inside, 10 minutes by default).

## Context

The hub is not the only thing that starts work. Workers are separate services that claim from the database with
`FOR UPDATE SKIP LOCKED`, so telling the hub to stop would leave them claiming. Hosts may be on a private network or a
tailnet the machine running `trax deploy` cannot reach. And a deploy can die halfway, which must not leave every host
idle for good.

## Decision

- **The drain is a row, and every host reads it.** The job dispatcher skips its cycle, the manifest manager queues no
  scheduled or dependent run (its reapers still run), and a local worker checks inside its claim's transaction. Work a
  caller queues is still written to the queue and waits. Postgres, SQLite and InMemory all keep the row.
- **The row expires.** It holds while its `until` is ahead of the reading host's clock. A deploy sets it to its
  timeout plus a hold for the roll, and once the drain has finished waiting sets it again to lapse the hold from then,
  keeping its start. The deploy sizes the hold from the roll's own timeouts (`TRAX_DRAIN_HOLD`): on Kubernetes every
  Deployment's rollout and its rollback, on ECS an hour for the update and the circuit breaker's rollback, on compose
  and podman 10 minutes. The console and the API set a duration, 20 minutes by default and at
  most a day. A deploy ends its own drain once every service has rolled and when it refuses, and a crashed or
  interrupted deploy's row lapses. A scheduler host that starts while it holds leaves it in place and skips its
  stuck-run recovery.
- **A deploy ends only a drain it set.** Its drain replaces a lapsed drain or an earlier deploy's, and refuses when an
  operator's is in force, naming who set it and until when, unless `--force`, which takes it over. Its resume ends
  only a drain recorded as started by `deploy`, and leaves an operator's in place; the console and the API record an
  operator named `deploy` as `deploy (operator)`. Resume in the console or the API ends any drain.
- **A schedule due while drained is a misfire.** Nothing is queued; when the drain ends, the manifest's misfire policy
  (or the scheduler's default) decides as it does for any late occurrence. No new setting.
- **Busy is what a replaced host would cut off.** A run that is Pending or InProgress, except a Pending run whose job
  waits in the queue unclaimed (it survives the roll) and the scheduler's own trains; and a state-machine instance not
  at rest, meaning one with an effect in flight or whose invoked run is busy. Machines already record both on the
  instance row (`effect_token`, `invoke_token`), so no machine definition marks resting states.
- **The deploy drains from inside.** It runs the new version's image once with `--trax-drain <timeout>`, as it runs
  `--trax-migrate`: a Kubernetes Job, an ECS run-task, a one-shot compose or podman container. The process sets the
  row, waits 5 seconds for any host that read it just before, then polls the busy list. Empty, it exits 0 and leaves
  the row for the roll; past the timeout it ends the drain and exits non-zero naming what is busy, unless
  `TRAX_DRAIN_FORCE=true` (`trax deploy --force`), when it exits 0 with the row kept. `--trax-resume` ends it.
- **The console and the API share one path.** Drain and Resume on the console's scheduler page and
  `operations.config.drain` / `resume` call `IOperationsService.DrainAsync` / `EndDrainAsync`, under the operations
  gate (central 0022).

## Rejected

- **Telling the hub over HTTP.** Workers would not hear it, and the hub may be unreachable from the deploying machine.
- **A flag with no expiry.** A deploy that dies leaves dispatch paused until someone notices.
- **Skipping or catching up schedules as a drain-specific rule.** The misfire policy already answers it.
- **Refusing without waiting, or waiting without a limit** (2026-11-16).
- **Marking resting states on the machine definition.** The instance row already says whether an effect or a run is in
  flight.

## Consequences

- During the deploy that brings the table in, hosts on the previous version do not read it; that first drain covers
  only the hosts already on the new version.
- The roll starts the new hub beside the old one while the drain still holds, so neither starts new work and the new
  hub's recovery fails nothing, even after a forced drain left runs going. The drain ends only after every service has
  rolled: a worker the roll has not replaced yet claims nothing it would be cut off in. A run a forced roll does cut
  off is failed by the stale-run reaper: an ordinary train's once it passes its stale threshold, and a train left out
  of `MaxActiveJobs` (the scheduler's own, or `ExcludeFromMaxActiveJobs<T>()`), which has no timeout, once it started
  more than 20 minutes ago (the default drain timeout plus margin) and its host has written no heartbeat since. A
  heartbeat counts only from a process that started before the run, so a replacement that reuses the instance id (a
  pod replaced under the same name, dotnet again PID 1) does not keep it. A host that still beats keeps its run
  however long it takes. cli/0007 records the overlap.
- A crashed deploy leaves the hosts drained until the row lapses or someone resumes, even if a hub restarts.
- A train a request runs inline, a machine timer and a machine policy still run while drained. The drain waits for the
  runs they start like any other.
- A drain compares times on each host's clock, so a host whose clock is far off honours it early or late by that much.

## Exemplars

**Enforced elsewhere:** `DrainTests` in `Trax.Scheduler/tests/Trax.Scheduler.Tests.Integration` (the dispatcher, the
manifest manager, a worker, a lapsed row, misfire after the drain, the starting hub, two hubs overlapping);
`DrainStoreTests`, `DrainCommandTests` and `TraxDrainTests` in `Trax.Effect/tests/Trax.Effect.Tests.Integration`, and
`SqliteDrainTests` and `InMemoryDrainTests` beside them; `DrainOperationsE2ETests` and `ConfigOperationsTests` in `Trax.Api/tests/Trax.Api.Tests`
(GraphQL and the operator gate); the deploy targets' tests in `Trax.Cli/tests/Trax.Cli.Tests`.

## Changelog

- **2026-12-03**: A refused drain logs its message alone and then escapes `RunTraxAsync`, printed as one line with no
  stack trace, so the process ends non-zero whatever `Main` returns. The deploy's hint follows the cause its log
  names: an operator's drain in force says to resume it or use `--force`, a drain ended or replaced while it waited
  says to look at the drain and deploy again.
- **2026-12-02**: The reaper counts a heartbeat for a left-out train's run only from a process that started before the
  run. A replacement that reused the instance id kept the dead process's run alive, and every later drain waited on it.
- **2026-12-02**: A deploy no longer ends or replaces a drain an operator set. Its drain overwrote one in force,
  cutting it to the deploy's hold, and its resume deleted the row whoever set it, so a drain set for an incident ended
  with the roll and nothing said so.
- **2026-11-25**: The stale-run reaper covers the trains left out of `MaxActiveJobs` too, by their host's heartbeat.
  It skipped them, and they had only the startup recovery a hub skips while drained, so a forced roll could leave one
  InProgress for good and every later drain waited on it.
- **2026-11-25**: A deploy's drain holds for a time sized from the roll's own timeouts, from when it finished waiting,
  rather than a fixed 10 minutes past its timeout. A forced roll whose new hub never got ready waited out its rollout
  and a rollback with the drain already lapsed, so the pods put back started undrained and recovered runs still going.
- **2026-11-25**: A starting scheduler host no longer ends the drain, and skips its stuck-run recovery while one
  holds. Ending it at the first new hub let workers not yet rolled claim work they were then cut off in, and a forced
  roll's new hub failed the runs the old one was still finishing.
- **2026-11-24**: Recorded.
