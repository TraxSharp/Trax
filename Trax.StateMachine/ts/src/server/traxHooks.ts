// The hooks a generated client (`trax client`) exports, bound to its connection: each machine's two hooks, and
// useRunProgress. They render again when configureTrax is called, onto a server over the new connection.

import { useEffect, useState, useSyncExternalStore } from 'react';
import type {
  RunProgressEventLike,
  RunProgressLike,
  RunProgressReader,
  RunStepLike,
} from '../client/runProgress';
import type { TraxClient } from '../client/traxClient';
import type { MachineSpec, TypedMachine } from '../typed';
import type { MachineServer } from './serverController';
import {
  useRememberedMachine,
  type UseRememberedMachineOptions,
  type UseRememberedMachineResult,
} from './useRememberedMachine';
import { useServerMachine, type UseServerMachineOptions, type UseServerMachineResult } from './useServerMachine';

/** One machine's hooks over a generated client's connection. */
export interface MachineHooks<Spec extends MachineSpec> {
  /**
   * One instance: the given id, or one started with `startInput`. A start in flight is kept per user (the `user` given
   * to configureTrax), so it is never sent again as another user.
   */
  use(options?: Omit<UseServerMachineOptions, 'server'>): UseServerMachineResult<Spec>;
  /**
   * The instance this browser keeps across visits for the `user` given to configureTrax, started when there is none.
   * Each user's instance is kept under a key of its own (`trax.<machine id>.<user>`; `rememberKey` replaces the
   * `trax.<machine id>` it starts with), so a browser two people sign in to never opens one's instance for the other.
   */
  useRemembered(
    options?: Omit<UseRememberedMachineOptions, 'server' | 'rememberKey'> & { rememberKey?: string },
  ): UseRememberedMachineResult<Spec>;
}

/** The two hooks of `machine`, over `client` and the server `server` returns (the client's `machineServer`). */
export function createMachineHooks<Spec extends MachineSpec>(
  client: TraxClient,
  machine: TypedMachine<Spec>,
  server: () => MachineServer,
): MachineHooks<Spec> {
  const { subscribeTrax, traxGeneration, traxConnection } = client;
  return {
    use(options = {}) {
      useSyncExternalStore(subscribeTrax, traxGeneration, traxGeneration);
      const { user } = traxConnection();
      const startStorageKey =
        options.startStorageKey !== undefined
          ? options.startStorageKey
          : `trax-start:${machine.id}` + (user === undefined ? '' : '.' + encodeURIComponent(user));
      return useServerMachine(machine, { ...options, startStorageKey, server: server() });
    },
    useRemembered({ rememberKey, ...options } = {}) {
      useSyncExternalStore(subscribeTrax, traxGeneration, traxGeneration);
      const { user } = traxConnection();
      if (user === undefined)
        throw new Error(
          `The remembered hook of '${machine.id}' keeps an instance per user: give configureTrax the signed-in user's id as \`user\`.`,
        );
      const key = (rememberKey ?? `trax.${machine.id}`) + '.' + encodeURIComponent(user);
      return useRememberedMachine(machine, { ...options, rememberKey: key, server: server() });
    },
  };
}

/** A run as useRunProgress shows it. */
export interface RunProgressView<Run extends RunProgressLike> {
  /** The run shown: the one asked for, or the retry that followed it. */
  runId: string | null;
  /** The runs before it, oldest first: each failed, and the scheduler retried it. */
  earlier: string[];
  state: Run['state'] | null;
  steps: Run['steps'][number][];
  failure: string | null;
  problem: Run['problem'] | null;
  /** The stream ended: the run ended with no retry to follow, or the host refused it. */
  ended: boolean;
}

/**
 * The useRunProgress hook over `client` and `progress` (createRunProgress over the same client). It keeps your run
 * current: read once, then followed until it ends. A step replaces the one at its position, a lost event reads the run
 * again, and a failed run the scheduler retries is followed into its retry. After configureTrax the run is read and
 * followed again over the new connection, starting from nothing: what was shown before, ended or refused included,
 * belonged to the connection before. When configureTrax names another `user`, a run id given before is the previous
 * user's and is not followed until a run id is given again. Pass null to follow nothing.
 */
export function createRunProgressHook<Run extends RunProgressLike, Event extends RunProgressEventLike>(
  client: TraxClient,
  progress: RunProgressReader<Run, Event>,
): (runId: string | null | undefined) => RunProgressView<Run> {
  const { subscribeTrax, traxGeneration, traxConnection } = client;
  const { readRunProgress, followRunProgress } = progress;
  type View = RunProgressView<Run>;
  type Step = Run['steps'][number];
  const nothingYet: View = { runId: null, earlier: [], state: null, steps: [], failure: null, problem: null, ended: false };
  const withStep = (steps: readonly Step[], step: Step): Step[] => {
    const key = (s: RunStepLike) => `${s.position}:${s.kind}`;
    const at = steps.findIndex((s) => key(s) === key(step));
    return at < 0 ? [...steps, step] : steps.map((s, i) => (i === at ? step : s));
  };

  return function useRunProgress(runId) {
    // configureTrax closes the socket the stream is on: the run is followed again over the new one.
    const generation = useSyncExternalStore(subscribeTrax, traxGeneration, traxGeneration);
    // The view, and the configureTrax it was made under: one made under an earlier one is never shown.
    const [held, setHeld] = useState<{ generation: number; view: View }>({ generation, view: nothingYet });
    // The user given to configureTrax: a run id is followed only for the user it was given under.
    const user = generation === 0 ? undefined : traxConnection().user;
    const [current, setCurrent] = useState<{
      asked: string | null | undefined;
      run: string | null | undefined;
      earlier: string[];
      user: string | undefined;
    }>({ asked: runId, run: runId, earlier: [], user });
    if (current.asked !== runId) setCurrent({ asked: runId, run: runId, earlier: [], user });
    // Another user signed in while the run id stayed: it was the previous user's, so nothing is followed until a run
    // id is given again. A token refresh for the same user follows it again.
    const kept = current.asked === runId && current.user === user;
    const following = current.asked === runId ? (kept ? current.run : null) : runId;
    const earlier = kept ? current.earlier : [];

    useEffect(() => {
      if (!following) return;
      let live = true;
      let last = 0;
      // How many events the stream delivered: a read sent before the last of them answers with an older run.
      let events = 0;
      // The view of this run on this connection: what was held, when it was, else an empty one.
      const setView = (change: (v: View) => View) =>
        setHeld((h) => ({
          generation,
          view: change(h.generation === generation && h.view.runId === following ? h.view : { ...nothingYet, runId: following }),
        }));
      // The read and the stream can both report the retry: the first moves on to it, the second finds it moved.
      const retry = (next: string) => {
        if (live) setCurrent((c) => (c.run === following ? { ...c, run: next, earlier: [...c.earlier, following] } : c));
      };
      // A read answered after an event arrived never shows its state over the event's: only the steps it holds that no
      // event has reported are added. One that was sent for lost events is sent again, until it answers with no event
      // since.
      const read = (forLost: boolean): Promise<void> => {
        const sent = events;
        return readRunProgress(following).then(
          (run) => {
            if (!live) return;
            if (run.retriedAs) return retry(run.retriedAs);
            if (events !== sent) {
              setView((v) => ({ ...v, steps: v.steps.reduce(withStep, [...run.steps]) }));
              if (forLost) void read(true);
              return;
            }
            setView((v) => ({ ...v, state: run.state, steps: [...run.steps], failure: run.failure, problem: run.problem }));
          },
          () => undefined,
        );
      };
      // The host pushes a step as the run takes it and writes it for a read a little later, so a hook mounted mid-run
      // can miss a step in both: its read was answered before the step was written, its stream began after the step
      // was pushed. The run is read again once the stream is open and once more after it ends, and the steps it holds
      // that the stream did not report are added, in order of position.
      const fill = () =>
        readRunProgress(following).then(
          (run) => {
            if (live && !run.retriedAs)
              setView((v) => ({
                ...v,
                steps: v.steps.reduce(withStep, [...run.steps]).sort((a, b) => a.position - b.position),
              }));
          },
          () => undefined,
        );
      void read(false);
      const stop = followRunProgress(
        following,
        (event) => {
          events += 1;
          if (event.retriedAs) return retry(event.retriedAs);
          if (last !== 0 && event.sequence !== last + 1) void read(true);
          else if (events === 1) void fill();
          last = event.sequence;
          setView((v) => ({
            ...v,
            state: (event.state ?? v.state) as View['state'],
            steps: event.step ? withStep(v.steps, event.step as Step) : v.steps,
            failure: event.failure ?? v.failure,
            problem: (event.problem ?? v.problem) as View['problem'],
          }));
        },
        (error) => {
          // The stream of an earlier connection ends when configureTrax closes its socket, not when the run does.
          if (!live || generation !== traxGeneration()) return;
          setView((v) => ({ ...v, ended: true }));
          if (error === undefined) void fill();
        },
      );
      return () => {
        live = false;
        stop();
      };
    }, [following, generation]);
    // A view of an earlier run or connection is not shown: a run just asked for, retried into, or followed again after
    // configureTrax starts empty.
    const shown = held.generation === generation && held.view.runId === (following ?? null);
    return { ...(shown ? held.view : { ...nothingYet, runId: following ?? null }), earlier };
  };
}

/** A pushed view as its hook shows it. */
export interface ViewState<T> {
  /** The view as the host last pushed it, or null before the first push. */
  view: T | null;
  /** Why the host ended the stream (a TraxOperationError coded `FORBIDDEN`, say), or null while it is open. */
  error: unknown;
}

/**
 * The hook of a pushed view over `client`: `watch` (a generated `watch<View>View`) while the component is mounted,
 * the latest view it hands over, and why the stream ended, if it did. After configureTrax it is watched again over the
 * new connection, from nothing. Before configureTrax it watches nothing.
 */
export function createViewHook<T>(
  client: TraxClient,
  watch: (onView: (view: T) => void, onEnd?: (error?: unknown) => void) => () => void,
): () => ViewState<T> {
  const { subscribeTrax, traxGeneration } = client;
  return function useView() {
    const generation = useSyncExternalStore(subscribeTrax, traxGeneration, traxGeneration);
    // What was pushed, and the configureTrax it was pushed under: what an earlier connection pushed is never shown.
    const [held, setHeld] = useState<{ generation: number; state: ViewState<T> } | null>(null);
    useEffect(() => {
      if (generation === 0) return;
      let live = true;
      const stop = watch(
        (view) => {
          if (live) setHeld({ generation, state: { view, error: null } });
        },
        (error) => {
          if (live && error !== undefined && generation === traxGeneration())
            setHeld((h) => ({ generation, state: { view: h?.generation === generation ? h.state.view : null, error } }));
        },
      );
      return () => {
        live = false;
        stop();
      };
    }, [generation]);
    return held !== null && held.generation === generation ? held.state : { view: null, error: null };
  };
}
