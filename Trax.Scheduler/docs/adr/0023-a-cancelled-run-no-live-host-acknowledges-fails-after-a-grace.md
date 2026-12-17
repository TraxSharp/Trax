---
authors: [Theauxm]
areas: [scheduling]
status: accepted
---

# A cancelled run that no live host acknowledges fails after a grace

A timeout only asks a run to stop: it sets the run's cancel flag and cancels its token on the host
running it. When the host is gone (a Lambda killed at its deadline, a crashed worker) or the
junction waits on a call the token never reached, nothing answers, and the run used to stay
`InProgress`, holding back its manifest, until the stale timeout an hour after it started. Now a
run whose cancellation was requested is failed `CancellationNotAcknowledged` once it is
`UnacknowledgedCancelGrace` (15 minutes by default) past its own timeout, if the host named by its
`HostInstanceId` has not beaten within that grace. A run on a host that still beats is left to
cancel cooperatively and to the stale timeout.

## Status

**Accepted.**

## Considered options

**Shorten `StaleInProgressTimeout`.** Rejected: it applies to every run, so a long run on a
healthy worker would be failed while still working, and the stale timeout is also what keeps a
run that overran its own timeout alive long enough for cooperative cancellation to land.

**Fail a cancelled run once the cancel has had a fixed time, whatever its host.** Rejected: a run
on a live host may still be unwinding (a transaction rolling back, a slow call returning), and
failing it lets the manifest start a second run beside the first. The heartbeat is the one signal
that tells a host that can still act on the cancel from one that cannot.

**Record the moment the cancel was requested.** Not needed: the cancel is requested at the first
cycle after the run's timeout, so the grace is measured from the timeout, and no column is added
to `trax.metadata`.

## Consequences

**A run with no recorded host is failed after the grace.** A Lambda runner builds no hosted
services, so it writes no heartbeat and nothing can vouch for its run. That is why the default
grace is AWS Lambda's longest invocation: a run that far past its timeout cannot still be inside
one.

**A host is judged by the heartbeat row of the process that ran the run.** A row whose process
started after the run (a replacement reusing the instance id) does not keep the run alive.

**The work on a live host is not stopped.** The reaper changes the record, not the process. A
junction blocked on a call that takes no token keeps waiting until the process restarts; the fix
is in the junction, and the docs say how.

**Excluded trains keep their own path.** A train excluded from `MaxActiveJobs` has no timeout, so
it is judged only by its host, after `ExcludedOrphanedAfter`.

## Exemplars

- `ReapStaleInProgressMetadataJunctionTests` pins each clause: failed past the grace with no live
  host, with a host that stopped beating, with an instance id a later process reuses, and with no
  host; left alone inside the grace, on a live host, when no cancel was requested, and for an
  excluded train.
- [ManifestManager](/docs/scheduler/admin-trains/manifest-manager) and
  [A run that ignores its token](/docs/scheduler/cancellation-and-timeouts#a-run-that-ignores-its-token)
  are the rules this produces.

Not covered: nothing checks that a junction passes its token on; that is TRX0040 in
Trax.Analyzers, in the app's own build.

## Changelog

- **2026-12-17**: Recorded.
