import { ClientProblemCode, RefusalCode, type ProblemCode } from '../results';
import { eventRefusal } from '../machine';
import type { Problem } from '../problem';
import type { PlannedEvent } from '../plan';
import { newRequestId as defaultRequestId } from './requestId';
import { requireDelays } from '../client/transport';
import { MAX_NESTING, nestsTooDeep } from '../nesting';
import { ownMember } from '../rules/interpreter';
import type { InputArgs, MachineSpec, StateOf, TriggerOf, TypedMachine, TypedSnapshot } from '../typed';

// The server-authoritative controller: the server owns the instance, the twin only predicts. Every event goes
// to the server under its own requestId, the server's answer (or a pushed snapshot) replaces the prediction,
// and snapshots are ordered by `revision` within one incarnation (`rowId`): anything at or below the revision
// held is dropped, the controller's own answers included. An answer with no revision cannot be ordered: it is taken,
// and so is whatever comes after it. A push without one is dropped before it gets here, and the instance read again
// (`createMachineServer`). See
// Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md.

/** One full server snapshot, with the values that travel beside it rather than inside the canonical wire. */
export interface ServerSnapshot {
  /**
   * The row's incarnation: a delete and re-create gives a new one, which restarts `revision`. Absent when the answer
   * does not carry it (the typed `get` and event answers carry only the revision); the controller then takes it to be
   * the incarnation it holds.
   */
  rowId?: string | null;
  /**
   * Bumped by the database on every write of the row. Null on an answer when the store records none: the snapshot
   * cannot be ordered, so it is never dropped as stale, and whatever comes after it is taken. A push carries one
   * always: `createMachineServer` drops a push without one, and reads the instance again, rather than deliver a
   * snapshot it cannot order.
   */
  revision: number | null;
  state: string;
  context: Record<string, unknown>;
  /**
   * When the state's timer is due (ISO-8601 instant), from the database clock; null when the state has no timer or
   * the server cleared it, which the controller always honours. Absent when the answer does not carry it or cannot
   * know it (a replay of a request the instance has moved past): the controller then keeps the due time it holds
   * while the state stays, and otherwise reads the instance once for it if the state is timed.
   */
  dueAt?: string | null;
}

/** A refusal the server answers with. `code` is the contract (`GUARD_FAILED`, `CLIENT_DIVERGENCE`, ...). */
export interface ServerProblem {
  kind: 'problem';
  code: ProblemCode;
  message: string;
}

/** The answer to `start`: the new instance's id and its first snapshot, or a refusal. */
export type StartResponse = { kind: 'started'; id: string; snapshot: ServerSnapshot } | ServerProblem;
/** The answer to one event: the snapshot the server stored, or a refusal. */
export type EventResponse = { kind: 'ok'; snapshot: ServerSnapshot } | ServerProblem;
/** The answer to `get`: the instance's current snapshot, or a refusal (`NOT_FOUND` when there is none to read). */
export type GetResponse = { kind: 'ok'; snapshot: ServerSnapshot } | ServerProblem;

/** What the change stream of one instance delivers. */
export type StreamMessage =
  | { type: 'snapshot'; snapshot: ServerSnapshot }
  /**
   * The instance was deleted. Needs no re-read. With `notFound`, the server answered NOT_FOUND instead, which it
   * answers alike for an instance that is missing and one that is not the caller's. `createMachineServer` gives it the
   * reason `completed`.
   */
  | { type: 'gone'; notFound?: boolean; reason?: StreamEndReason }
  /** The transport reconnected after a drop: anything may have been missed. */
  | { type: 'reconnected' }
  /**
   * The stream ended because the server no longer serves this client's version of the machine. `createMachineServer`
   * gives it the reason `refused`.
   */
  | { type: 'client-outdated'; reason?: StreamEndReason }
  /**
   * The transport ended the stream for good, for a reason of its own (a generated client's `CONNECTION_CHANGED`, or
   * `UNAUTHENTICATED` or `FORBIDDEN` for a socket the host refused, both `refused`; `STREAM_LOST` for a stream that was
   * `lost`, `TRANSPORT_ERROR` for one that `failed`): it is not subscribed again, and the controller stops with this
   * code and message.
   */
  | { type: 'ended'; code: string; message: string; reason?: StreamEndReason };

/**
 * Why a change stream ended for good, the same four reasons in the TypeScript, C# and Rust clients:
 * - `completed`: the host finished it (the instance is gone, or the server answered `NOT_FOUND`).
 * - `refused`: the host turned the caller away (a socket closed with 4401 or 4403, a stream refused with an
 *   authorization error or a code the caller marked terminal, or `CLIENT_OUTDATED`). Subscribing again would get the
 *   same answer, so it is not tried.
 * - `lost`: the socket kept dropping the stream and it could not be subscribed again within
 *   `maxResubscribeAttempts` tries in a row.
 * - `failed`: anything else that ends it, such as a socket whose `subscribe` threw.
 */
export type StreamEndReason = 'completed' | 'refused' | 'lost' | 'failed';

/**
 * The seam to the server: the machine's own start / event / get operations and its change stream. A
 * rejected promise is a transport error, unless `endedBy` says it ends the controller; a refusal is a resolved
 * {@link ServerProblem}. `createMachineServer` builds one over a host's typed `machines` root and its push
 * subscription.
 */
export interface MachineServer {
  start(input: unknown, requestId: string): Promise<StartResponse>;
  event(request: {
    id: string;
    trigger: string;
    input?: unknown;
    requestId: string;
    /** The canonical wire of the snapshot the twin predicted, when it predicted one. */
    clientResult?: string;
  }): Promise<EventResponse>;
  get(id: string): Promise<GetResponse>;
  /** Registers a listener for the instance's changes; the returned function closes it. */
  subscribe(id: string, onMessage: (message: StreamMessage) => void): () => void;
  /**
   * The code and message a rejected request ends the controller with for good, as an `ended` stream message does
   * (a generated client's `CONNECTION_CHANGED`), or null for a transport failure that `retry` may resend. Absent:
   * every rejection is a transport failure.
   */
  endedBy?(error: unknown): { code: string; message: string } | null;
}

/**
 * Why a controller stopped for good: the instance is gone, this client is out of date and must reload, or the
 * transport ended the stream with a code of its own (an `ended` message, such as `CONNECTION_CHANGED`).
 */
export interface ServerMachineError {
  code: typeof ClientProblemCode.Gone | typeof RefusalCode.ClientOutdated | (string & {});
  message: string;
  /**
   * With `GONE`: true when the stream said the instance was deleted or expired, false when the server answered
   * `NOT_FOUND`, which does not tell a missing instance from one that is not the caller's.
   */
  deleted?: boolean;
}

/** What a controller holds, as one immutable value: a new object on every change, the same one otherwise. */
export interface ServerMachineView<Spec extends MachineSpec> {
  /** `loading` until the first server snapshot, `stopped` after `gone`, `CLIENT_OUTDATED` or `ended`. */
  status: 'loading' | 'ready' | 'stopped';
  /** The instance id, once started or given. */
  id: string | null;
  /** What to show: the newest prediction while one is pending, else the server's snapshot. */
  snapshot: TypedSnapshot<Spec> | null;
  /** The last snapshot the server confirmed. */
  confirmed: TypedSnapshot<Spec> | null;
  rowId: string | null;
  revision: number | null;
  dueAt: string | null;
  /** Whether an event is in flight or queued. */
  pending: boolean;
  /** The last refusal or transport failure, shown until the next successful event. */
  problem: Problem | null;
  error: ServerMachineError | null;
  /**
   * Whether a `syncTo` is running, or the last one did not settle `synced`: what the page shows may not be what the
   * server holds, so a page holds a leave guard on it.
   */
  unsaved: boolean;
}

/** How a {@link ServerMachineController} is built. */
export interface ServerMachineOptions<Spec extends MachineSpec> {
  machine: TypedMachine<Spec>;
  server: MachineServer;
  /** An existing instance to open. Without it, `start` creates one with `startInput`. */
  id?: string;
  startInput?: unknown;
  /**
   * The requestId of the `start`, minted by `newRequestId` when omitted. A controller that replaces a disposed one
   * passes the same id, so the server answers the retried start with the instance it already created.
   */
  startRequestId?: string;
  /**
   * Mints a requestId; defaults to a v4 UUID, from `crypto.randomUUID`, or from `crypto.getRandomValues` where a page that
   * is not a secure context has no `randomUUID`. A custom one must mint 1 to 200 characters, not blank, with no
   * control character and no unpaired surrogate: the server answers any other id `INVALID_REQUEST_ID`. One that throws
   * fails the send (or the start) it was minting for as `INVALID_REQUEST_ID`, which sends nothing, and the queue goes on.
   */
  newRequestId?: () => string;
  /**
   * Delays, in milliseconds, between retries of a `SERVER_OUTDATED` answer (another node of a rolling deploy answered)
   * and of a read the transport failed. One retry per delay; after the last, the event fails and `retry` resends it.
   * Each is from 0 to 2^31 - 1 ms; any other throws when the controller is built.
   */
  retryDelays?: readonly number[];
  /**
   * The device's clock, which the twin reads for a rule that compares an age (`Within`, `OlderThan`). Such an event is
   * predicted with it, to show, and sent with no prediction: the server decides with its own clock. Defaults to the
   * system clock.
   */
  now?: () => Date;
}

/** What one `send` came to. */
export type SendOutcome =
  | { outcome: 'confirmed'; snapshot: ServerSnapshot }
  | { outcome: 'refused'; problem: Problem }
  | { outcome: 'failed'; problem: Problem }
  | { outcome: 'stopped'; error: ServerMachineError };

/**
 * Where `syncTo` takes the instance besides its target state: the event that writes the page's fields (its `trigger`
 * and `input`), or null when there are none, and the triggers, sent without input, that move between states.
 */
export interface SyncOptions<Spec extends MachineSpec> {
  fields?: PlannedEvent<TriggerOf<Spec>> | null;
  navigation: readonly TriggerOf<Spec>[];
}

/**
 * What one `syncTo` came to. `synced`: the server holds the target with the fields applied, and `snapshot` is what it
 * confirmed. `superseded`: a later `syncTo` took over. `unreachable`, `exceeded` and `invalid` (with the `trigger`,
 * the `target`, or the `code` of a fields input or a context nested too deep) are the planner's answers
 * (`SnapshotMachine.plan`); `exceeded` is also a sync that would send more than twice the machine's states in events.
 * `refused`, `failed` and `stopped` are what the event that ended it came to, as for `send`.
 */
export type SyncOutcome =
  | { outcome: 'synced'; snapshot: ServerSnapshot }
  | { outcome: 'superseded' }
  | { outcome: 'unreachable' }
  | { outcome: 'exceeded' }
  | { outcome: 'invalid'; trigger: string }
  | { outcome: 'invalid'; target: string }
  | { outcome: 'invalid'; code: 'INVALID_INPUT' | 'INVALID_CONTEXT' }
  | { outcome: 'refused'; problem: Problem }
  | { outcome: 'failed'; problem: Problem }
  | { outcome: 'stopped'; error: ServerMachineError };

/** The problem code of a send or read the transport could not deliver. */
export const TRANSPORT_FAILED = ClientProblemCode.TransportError;

/** The default delays between retries of a `SERVER_OUTDATED` answer or a failed read. */
export const DEFAULT_RETRY_DELAYS: readonly number[] = [250, 500, 1000, 2000, 4000];

const CLIENT_OUTDATED = RefusalCode.ClientOutdated;
const SERVER_OUTDATED = RefusalCode.ServerOutdated;
const CLIENT_DIVERGENCE = RefusalCode.ClientDivergence;
const NOT_FOUND = RefusalCode.NotFound;

// The refusals a sync reads the instance again for and plans once more: the server holds something other than what it
// planned from.
const REPLANNED: ReadonlySet<string> = new Set([
  RefusalCode.GuardFailed,
  RefusalCode.NoTransition,
  RefusalCode.ClientDivergence,
  RefusalCode.Conflict,
]);

type EventRequest = Parameters<MachineServer['event']>[0];

interface QueuedEvent {
  trigger: string;
  input: unknown[];
  /** Fixed once the event is first sent, so a retry carries exactly the same request. */
  request: EventRequest | null;
  settle: (outcome: SendOutcome) => void;
}

// Whether a snapshot at `incoming` is at or below one at `held`. A missing revision on either side cannot be ordered, so
// it is never older.
const olderOrSame = (incoming: number | null, held: number | null): boolean =>
  incoming !== null && held !== null && incoming <= held;

const refusal = (code: ProblemCode, message: string): Problem => ({ kind: 'rejected', code, message });

/**
 * A copy of an input a page passed, so that changing its object after the call changes neither the event nor the
 * prediction. The input is sent as JSON, so its JSON copy is what the server sees. Throws on a value JSON cannot carry.
 */
const copyOf = <T>(value: T): T => {
  if (value === undefined) return value;
  const text = JSON.stringify(value);
  if (text === undefined) throw new TypeError('The input is not a JSON value.');
  return JSON.parse(text) as T;
};

const transportFailure = (error: unknown): Problem => ({
  kind: 'transport',
  code: TRANSPORT_FAILED,
  message: error instanceof Error ? error.message : 'The server could not be reached.',
});

/**
 * Drives one instance of a machine the server owns. The server applies every transition; the twin only predicts.
 *
 * - **Events** are sent one at a time per instance, each under its own requestId, in the order `send` was called.
 *   While one is pending, the view shows the twin's prediction (sent as `clientResult`); the server's answer replaces
 *   it, and a refusal or a transport failure rolls it back to the last snapshot the server confirmed. An event the
 *   twin refuses is still sent, without a prediction: the server decides. An effect-bound event (one whose edge runs
 *   an effect) is sent with no input and no prediction, and nothing queued after it is predicted until it answers. So
 *   is an event with an edge that rests on a custom rule the twin holds no handler for (`TypedMachine.predicts`).
 * - **Ordering.** Every snapshot, pushed or answered, carries its revision. Anything at or below the revision held is
 *   dropped, so a skipped revision is harmless. An answer without one (a store that records none) is taken and cannot
 *   be ordered: the next snapshot, with a revision or without, is taken after it. The controller reads the instance again only after a reconnect, an
 *   incarnation change or a `CLIENT_DIVERGENCE`, once each.
 * - **Retries.** `SERVER_OUTDATED` is retried under the same requestId after each of `retryDelays`, never reloaded:
 *   an event, a read and the `start` that creates the instance alike.
 *   A transport failure ends the event (or the start) as `failed`; `retry` resends it under the same requestId, so
 *   the server replays it rather than applying it twice. A later event the server confirms supersedes it, and
 *   `retry` then has nothing to resend.
 * - **Stopping.** `gone` and `CLIENT_OUTDATED`, from the stream or an answer, stop the controller for good: the
 *   stream is closed and nothing more is sent. So do an `ended` stream message and a request rejected with an error
 *   the server's `endedBy` names; `retry` then sends nothing.
 * - **Timers** are the server's: `dueAt` is shown, never fired. Null means no timer, or one the server cleared; an
 *   answer that cannot know it leaves it out.
 * - **Syncing.** `syncTo` brings the server to where a page that ran ahead of it is: it plans from the confirmed
 *   snapshot, sends one event, and plans again from each answer. The view is `unsaved` until a sync settles `synced`.
 *
 * Framework-free; `useServerMachine` binds it to React through `subscribe` and `get`.
 * @see https://traxsharp.net/docs/sdk-reference/statemachine-api/typescript-package#talking-to-a-server
 */
export class ServerMachineController<Spec extends MachineSpec> {
  private readonly machine: TypedMachine<Spec>;
  private readonly server: MachineServer;
  private readonly startInput: unknown;
  private startRequestId: string | undefined;
  private readonly newRequestId: () => string;
  private readonly now: () => Date;
  private readonly retryDelays: readonly number[];
  private readonly listeners = new Set<() => void>();

  private id: string | null;
  private status: ServerMachineView<Spec>['status'] = 'loading';
  private confirmed: TypedSnapshot<Spec> | null = null;
  private rowId: string | null = null;
  private revision: number | null = null;
  private dueAt: string | null = null;
  private problem: Problem | null = null;
  private error: ServerMachineError | null = null;

  private readonly queue: QueuedEvent[] = [];
  private sending = false;
  private lastFailed: EventRequest | null = null;
  // Whether the `start` that creates the instance, or the first read of an instance opened by id, failed in a way
  // `retry` resends (a transport failure, or `SERVER_OUTDATED` past every retry), and who waits for the start or read
  // a retry resent.
  private startFailed = false;
  private readFailed = false;
  // Whether the start or the first read gave up (refused, failed, or past every retry) with no instance to send to:
  // every send settles NOT_READY until a `retry` opens one.
  private unopened = false;
  private readonly startWaiters: ((outcome: SendOutcome) => void)[] = [];

  // The newest sync (an older one stops at its next answer), whether the view is unsaved, and who waits for the queue to
  // empty or for a read to answer.
  private syncGeneration = 0;
  private unsaved = false;
  private readonly idleWaiters: (() => void)[] = [];
  private readonly readWaiters: (() => void)[] = [];

  private disposed = false;
  private started: Promise<void> | null = null;
  private closeStream: (() => void) | null = null;
  private readonly timers = new Set<ReturnType<typeof setTimeout>>();

  // A read of the instance in flight, the incarnation it was asked for (null: the one held), whether another is
  // owed once it answers and the incarnation that one asks for, and the newest push of a new incarnation seen meanwhile.
  private reloading = false;
  private reloadRowId: string | null = null;
  private reloadAgain = false;
  private reloadAgainRowId: string | null = null;
  private buffered: ServerSnapshot | null = null;
  // Whether a `CLIENT_DIVERGENCE` answer started the read in flight: the queue holds until it settles, so the next event
  // is predicted from what the read says rather than from what the twin got wrong.
  private diverged = false;

  private view: ServerMachineView<Spec>;

  constructor(options: ServerMachineOptions<Spec>) {
    this.machine = options.machine;
    this.server = options.server;
    this.id = options.id ?? null;
    this.startInput = options.startInput;
    this.startRequestId = options.startRequestId;
    this.newRequestId = options.newRequestId ?? defaultRequestId;
    this.now = options.now ?? (() => new Date());
    requireDelays(options.retryDelays, 'retryDelays');
    this.retryDelays = options.retryDelays ?? DEFAULT_RETRY_DELAYS;
    this.view = this.buildView();
  }

  /**
   * Starts the instance (or opens the given one): subscribes first, then reads the current snapshot, so no write
   * can fall between the two. Without an id it calls `start` once, under `startRequestId`, and subscribes to the
   * instance the server minted. Settles once the start or the first read has settled, after its retries: answered,
   * refused, or given up. Calling it again returns the same promise; a start that failed is resent by `retry`.
   */
  start(): Promise<void> {
    this.started ??= this.open();
    return this.started;
  }

  /**
   * Sends one event under a fresh requestId, after every earlier event of this instance has settled. A trigger the
   * machine does not declare as an event (an outcome, a timer, or a name it lacks) is refused at once with the code
   * `advance` gives it, and nothing is sent. The input is copied as JSON when it is called, so changing the object
   * afterwards changes neither the event nor the prediction; one JSON cannot carry, or nested deeper than 512 levels, is
   * refused with `INVALID_INPUT` and nothing is sent. While the controller holds no instance and is not opening one (its start was refused or failed, or
   * its first read gave up), a send settles `failed` with `NOT_READY`.
   */
  send<T extends TriggerOf<Spec>>(trigger: T, ...input: InputArgs<Spec, T>): Promise<SendOutcome> {
    if (this.error) return Promise.resolve({ outcome: 'stopped', error: this.error });
    if (this.disposed) return Promise.resolve(this.disposedOutcome());
    const undeclared = eventRefusal(this.machine.core.definition, trigger);
    if (undeclared) return Promise.resolve({ outcome: 'refused', problem: refusal(undeclared.code, undeclared.message) });
    // Checked before it is copied: no engine takes a value nested this deep, and copying one could exhaust the stack.
    if (input.some(nestsTooDeep))
      return Promise.resolve({
        outcome: 'refused',
        problem: refusal(RefusalCode.InvalidInput, `The input of '${trigger}' nests deeper than ${MAX_NESTING} levels.`),
      });
    let copied: unknown[];
    try {
      copied = input.map(copyOf);
    } catch (error) {
      const why = error instanceof Error ? error.message : String(error);
      return Promise.resolve({
        outcome: 'refused',
        problem: refusal(RefusalCode.InvalidInput, `The input of '${trigger}' cannot be sent as JSON: ${why}`),
      });
    }
    return this.enqueue({ trigger, input: copied, request: null });
  }

  /**
   * Resends what last failed (a transport failure, or `SERVER_OUTDATED` past every retry) under the same requestId,
   * so the server replays its recorded result if the first attempt did arrive: the `start` that creates the instance
   * while it has none, or the first read of an instance opened by id while none has answered, else the last event that
   * failed, unless a later event has been confirmed since, which
   * supersedes it, or is queued or in flight now (resending it then would apply it out of order, predicted from a state
   * the server has moved past): either answers `NOTHING_TO_RETRY`. A retried start or read settles `confirmed` with
   * the instance's snapshot.
   */
  retry(): Promise<SendOutcome> {
    if (this.error) return Promise.resolve({ outcome: 'stopped', error: this.error });
    if (this.disposed) return Promise.resolve(this.disposedOutcome());
    if (this.startFailed && this.id === null && this.startRequestId !== undefined) {
      this.startFailed = false;
      this.unopened = false;
      const requestId = this.startRequestId;
      return new Promise<SendOutcome>((resolve) => {
        this.startWaiters.push(resolve);
        void this.create(requestId, 0);
      });
    }
    if (this.readFailed && this.id !== null && this.confirmed === null) {
      this.readFailed = false;
      this.unopened = false;
      return new Promise<SendOutcome>((resolve) => {
        this.startWaiters.push(resolve);
        this.reload(null);
      });
    }
    const request = this.lastFailed;
    if (!request)
      return Promise.resolve({
        outcome: 'failed',
        problem: refusal(ClientProblemCode.NothingToRetry, 'No event has failed since the last one was retried.'),
      });
    // Every event in the queue was sent after the one that failed; it would go out behind them.
    if (this.queue.length > 0)
      return Promise.resolve({
        outcome: 'failed',
        problem: refusal(
          ClientProblemCode.NothingToRetry,
          'A later event is still being sent; the failed one cannot be resent after it.',
        ),
      });
    this.lastFailed = null;
    return this.enqueue({ trigger: request.trigger, input: request.input === undefined ? [] : [request.input], request });
  }

  /**
   * Brings the server to `target` with the fields event applied, moving through `navigation`: what a page that moves on
   * its twin and saves later sends to catch the server up. Once every earlier event has settled, it plans from the
   * snapshot the server last confirmed (`TypedMachine.plan`), sends the plan's first event as `send` does, and plans
   * again from each answer until the plan is empty. A refusal that says the server holds something else
   * (`GUARD_FAILED`, `NO_TRANSITION`, `CLIENT_DIVERGENCE`, `CONFLICT`) reads the instance once and plans again; a second
   * one settles it `refused`. An `undetermined` plan sends its events, then its trigger without a prediction. A later
   * `syncTo` supersedes this one, which settles `superseded` once its event in flight answers and sends nothing more.
   * No sync sends more than twice the machine's states in events. Before the first snapshot it settles `failed` with
   * `NOT_READY`. The fields and the navigation are copied when it is called, as `send` copies its input, and a fields
   * input JSON cannot carry settles `invalid` with `INVALID_INPUT`. Never throws.
   */
  async syncTo(target: StateOf<Spec>, options: SyncOptions<Spec>): Promise<SyncOutcome> {
    if (this.error) return { outcome: 'stopped', error: this.error };
    if (this.disposed) return this.disposedOutcome();
    let copied: SyncOptions<Spec>;
    try {
      const fields = options.fields ?? null;
      copied = {
        fields: fields === null ? null : { ...fields, input: copyOf(fields.input) },
        navigation: [...options.navigation],
      };
    } catch {
      return { outcome: 'invalid', code: RefusalCode.InvalidInput };
    }
    const generation = ++this.syncGeneration;
    this.unsaved = true;
    this.emit();
    const outcome = await this.runSync(generation, target, copied);
    if (generation === this.syncGeneration && !this.disposed) {
      this.unsaved = outcome.outcome !== 'synced';
      this.emit();
    }
    return outcome;
  }

  private async runSync(generation: number, target: StateOf<Spec>, options: SyncOptions<Spec>): Promise<SyncOutcome> {
    const budget = 2 * this.machine.states.length;
    const fields = options.fields ?? null;
    let sent = 0;
    let refusals = 0;
    // The revision the host answered this sync's fields event with, while it is the last event the sync had confirmed.
    let fieldsAnswered: { revision: number | null } | null = null;
    for (;;) {
      // A send made as the last one settled is queued by the time this runs again: wait for it too, so the plan is
      // made from what the server confirmed with nothing queued.
      do await this.idle();
      while (this.queue.length > 0 && !this.error && !this.disposed);
      if (generation !== this.syncGeneration) return { outcome: 'superseded' };
      if (this.error) return { outcome: 'stopped', error: this.error };
      if (this.disposed) return this.disposedOutcome();
      if (this.confirmed === null)
        return { outcome: 'failed', problem: refusal(ClientProblemCode.NotReady, 'The machine has not opened yet.') };

      const plan = this.machine.plan(this.confirmed, { target, fields, navigation: options.navigation });
      let events: PlannedEvent<TriggerOf<Spec>>[];
      switch (plan.result) {
        case 'plan':
          if (plan.events.length === 0) return { outcome: 'synced', snapshot: this.confirmedSnapshot() };
          events = [plan.events[0]];
          break;
        case 'undetermined':
          // At the target with only the fields event left, which rests on a rule the twin cannot evaluate: the host
          // applied it there when it confirmed it, and nothing has been confirmed since.
          if (
            fields !== null &&
            plan.trigger === fields.trigger &&
            plan.events.length === 0 &&
            this.confirmed.state === target &&
            fieldsAnswered !== null &&
            fieldsAnswered.revision === this.revision
          )
            return { outcome: 'synced', snapshot: this.confirmedSnapshot() };
          // Sent without a prediction: the twin cannot evaluate its edge (`pump` sees that too).
          events = [
            ...plan.events,
            fields !== null && fields.trigger === plan.trigger ? fields : { trigger: plan.trigger },
          ];
          break;
        case 'invalid':
          if ('code' in plan) return { outcome: 'invalid', code: plan.code };
          return 'target' in plan ? { outcome: 'invalid', target: plan.target } : { outcome: 'invalid', trigger: plan.trigger };
        default:
          return { outcome: plan.result };
      }

      for (const event of events) {
        if (sent >= budget) return { outcome: 'exceeded' };
        sent++;
        const answer = await this.enqueue({
          trigger: event.trigger,
          input: event.input === undefined ? [] : [event.input],
          request: null,
        });
        if (generation !== this.syncGeneration) return { outcome: 'superseded' };
        if (answer.outcome === 'stopped' || answer.outcome === 'failed') return answer;
        if (answer.outcome === 'refused') {
          fieldsAnswered = null;
          if (!REPLANNED.has(answer.problem.code) || ++refusals > 1) return answer;
          await this.readAgain();
          break;
        }
        fieldsAnswered =
          fields !== null && event.trigger === fields.trigger ? { revision: answer.snapshot.revision } : null;
      }
    }
  }

  // The confirmed snapshot with what travels beside it, as a server answer carries it.
  private confirmedSnapshot(): ServerSnapshot {
    const confirmed = this.confirmed!;
    return {
      rowId: this.rowId,
      revision: this.revision,
      state: confirmed.state,
      context: confirmed.context,
      dueAt: this.dueAt,
    };
  }

  // Settles once no event is queued or in flight, or the controller stopped.
  private idle(): Promise<void> {
    if (this.queue.length === 0 || this.error || this.disposed) return Promise.resolve();
    return new Promise((resolve) => this.idleWaiters.push(resolve));
  }

  // Reads the instance, or waits for the read already in flight (a `CLIENT_DIVERGENCE` starts one), and settles once
  // it has answered, or given up, or the controller stopped.
  private readAgain(): Promise<void> {
    return new Promise((resolve) => {
      this.readWaiters.push(resolve);
      if (!this.reloading) this.reload(null);
      if (!this.reloading) this.wake(this.readWaiters);
    });
  }

  private wake(waiters: (() => void)[]): void {
    for (const waiter of waiters.splice(0)) waiter();
  }

  /** The current view. The same object until something changes, as `useSyncExternalStore` requires. */
  get(): ServerMachineView<Spec> {
    return this.view;
  }

  /**
   * Calls `listener` after every change of the view; the returned function removes it. A listener that throws does not
   * stop the controller or the other listeners: the error is rethrown on a microtask.
   */
  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  /** Whether the twin allows `trigger` from what is shown. Always false before the first snapshot and once stopped. */
  can<T extends TriggerOf<Spec>>(trigger: T, ...input: InputArgs<Spec, T>): boolean {
    const shown = this.view.snapshot;
    if (!shown || this.status === 'stopped') return false;
    // An effect-bound trigger's guard reads an input only the server's effect runner has, so its rules on that input
    // count as passing and its rules on the context still decide.
    if (this.machine.isEffectBound(trigger)) return this.couldFireWithoutInput(shown, trigger);
    // An edge that rests on the time of the move is judged with the device's clock.
    if (this.clocked(shown.state, trigger))
      return this.machine.core.canFire(shown, trigger, input[0], { now: this.now() });
    // An edge that rests on a custom rule the twin holds no handler for is the server's to judge.
    if (!this.machine.predicts(shown.state, trigger)) return this.machine.available(shown).includes(trigger);
    return this.machine.can(shown, trigger, ...input);
  }

  private couldFireWithoutInput(shown: TypedSnapshot<Spec>, trigger: TriggerOf<Spec>): boolean {
    if (!this.machine.available(shown).includes(trigger)) return false;
    try {
      return this.machine.core.definition.transitions.some(
        (t) =>
          t.from === shown.state &&
          t.trigger === trigger &&
          (t.guard == null || t.guard(shown.context, undefined, { inputUnknown: true })) &&
          (t.checks ?? []).every((c) => c.guard(shown.context, undefined, { inputUnknown: true })),
      );
    } catch {
      return false;
    }
  }

  /** The triggers the twin allows from what is shown; none before the first snapshot or once stopped. */
  available(): TriggerOf<Spec>[] {
    const shown = this.view.snapshot;
    if (!shown || this.status === 'stopped') return [];
    return this.machine.available(shown);
  }

  /** Closes the stream and drops every late answer. Pending sends settle as `failed` with the code `disposed`. */
  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    this.close();
    for (const timer of this.timers) clearTimeout(timer);
    this.timers.clear();
    for (const queued of this.queue.splice(0)) queued.settle(this.disposedOutcome());
    this.settleStart(this.disposedOutcome());
    this.wake(this.idleWaiters);
    this.wake(this.readWaiters);
    this.listeners.clear();
  }

  // ── Opening ────────────────────────────────────────────────────────────────────────────────────

  // Settles once the start or the first read has: answered, been refused, or given up past its retries.
  private open(): Promise<void> {
    if (this.disposed || this.error) return Promise.resolve();
    return new Promise<void>((resolve) => {
      this.startWaiters.push(() => resolve());
      if (this.id !== null) {
        this.listen(this.id);
        if (this.error) return;
        void this.read(null);
        return;
      }
      try {
        this.startRequestId ??= this.newRequestId();
      } catch (error) {
        // Nothing can be started without an id to replay it under: the start fails, as a send whose minter threw does.
        const why = error instanceof Error ? error.message : String(error);
        this.problem = refusal(RefusalCode.InvalidRequestId, `The request id minter threw: ${why}`);
        this.emit();
        this.settleStart({ outcome: 'failed', problem: this.problem });
        this.notOpened();
        return;
      }
      void this.create(this.startRequestId, 0);
    });
  }

  // Calls `start` under one requestId for every attempt, `retry` included, so a retry the server already answered
  // replays the instance it created rather than creating another.
  private async create(requestId: string, attempt: number): Promise<void> {
    if (this.disposed || this.error) return;
    let answer: StartResponse;
    try {
      answer = await this.server.start(this.startInput, requestId);
    } catch (error) {
      if (this.disposed) return;
      // Stopping settles whoever waits for the start.
      if (this.endedBy(error)) return;
      this.problem = transportFailure(error);
      this.startFailed = true;
      this.emit();
      this.settleStart({ outcome: 'failed', problem: this.problem });
      this.notOpened();
      return;
    }
    if (this.disposed) return;
    if (answer.kind === 'problem') {
      if (answer.code === SERVER_OUTDATED && attempt < this.retryDelays.length) {
        // Another node of a rolling deploy answered: retry, and another node may run this version.
        this.later(attempt, () => void this.create(requestId, attempt + 1), () => {});
        return;
      }
      if (answer.code === CLIENT_OUTDATED) {
        this.stop({ code: RefusalCode.ClientOutdated, message: answer.message });
        return;
      }
      this.problem = refusal(answer.code, answer.message);
      const retryable = answer.code === SERVER_OUTDATED;
      this.startFailed = retryable;
      this.emit();
      this.settleStart({ outcome: retryable ? 'failed' : 'refused', problem: this.problem });
      this.notOpened();
      return;
    }
    this.id = answer.id;
    this.problem = null;
    this.listen(answer.id);
    // A stream that could not be subscribed stopped the controller, which settled the start as stopped.
    if (this.error) return;
    // The stream's first event is the instance as it is then, so a write between the answer and the subscription
    // reaches it there; the answer itself is the snapshot to show until then.
    this.accept(answer.snapshot, 'answer');
    // A snapshot the twin cannot read stopped the controller, which settled the start as stopped.
    if (this.error) return;
    this.emit();
    this.settleStart({ outcome: 'confirmed', snapshot: answer.snapshot });
    this.pump();
  }

  private settleStart(outcome: SendOutcome): void {
    for (const waiter of this.startWaiters.splice(0)) waiter(outcome);
  }

  // Subscribes to the instance's stream. A server whose subscribe throws (a socket the page disposed) has no stream to
  // follow: the controller stops as TRANSPORT_ERROR, which settles the start and every send, rather than leaving them
  // waiting.
  private listen(id: string): void {
    let open = true;
    let close: () => void;
    try {
      close = this.server.subscribe(id, (message) => {
        if (open && !this.disposed && !this.error) this.onStream(message);
      });
    } catch (error) {
      open = false;
      const why = error instanceof Error ? error.message : String(error);
      this.stop({ code: TRANSPORT_FAILED, message: `The stream could not be subscribed: ${why}` });
      return;
    }
    this.closeStream = () => {
      if (!open) return;
      open = false;
      close();
    };
  }

  private close(): void {
    const close = this.closeStream;
    this.closeStream = null;
    close?.();
  }

  private onStream(message: StreamMessage): void {
    switch (message.type) {
      case 'snapshot':
        if (this.accept(message.snapshot, 'push')) this.emit();
        this.pump();
        return;
      case 'gone':
        this.stop(
          message.notFound
            ? { code: ClientProblemCode.Gone, message: 'The server holds no such instance for this caller.', deleted: false }
            : { code: ClientProblemCode.Gone, message: 'The instance was deleted or expired.', deleted: true },
        );
        return;
      case 'client-outdated':
        this.stop({ code: RefusalCode.ClientOutdated, message: 'The server no longer serves this version of the machine. Reload.' });
        return;
      case 'ended':
        this.stop({ code: message.code, message: message.message });
        return;
      case 'reconnected':
        this.reload(null);
        return;
      default:
        // An unknown message is not a reason to trust anything: read the instance again.
        this.reload(null);
    }
  }

  // ── Reading ────────────────────────────────────────────────────────────────────────────────────

  private reload(rowId: string | null): void {
    if (this.reloading) {
      this.reloadAgain = true;
      return;
    }
    this.reloadRowId = rowId;
    void this.read(rowId);
  }

  private async read(rowId: string | null, attempt = 0): Promise<void> {
    if (this.disposed || this.error || this.id === null) return;
    this.reloading = true;
    this.reloadRowId = rowId;
    const id = this.id;
    let answer: GetResponse;
    try {
      answer = await this.server.get(id);
    } catch (error) {
      if (this.disposed || this.error) return;
      if (this.endedBy(error)) {
        this.endRead();
        return;
      }
      this.problem = transportFailure(error);
      this.emit();
      this.later(attempt, () => void this.read(rowId, attempt + 1), () => this.readGaveUp('failed'));
      return;
    }
    if (this.disposed || this.error) return;

    if (answer.kind === 'problem') {
      if (answer.code === SERVER_OUTDATED && attempt < this.retryDelays.length) {
        this.later(attempt, () => void this.read(rowId, attempt + 1), () => this.readGaveUp('failed'));
        return;
      }
      if (answer.code === CLIENT_OUTDATED) {
        this.endRead();
        this.stop({ code: RefusalCode.ClientOutdated, message: answer.message });
      } else if (answer.code === NOT_FOUND) {
        this.endRead();
        this.stop({ code: ClientProblemCode.Gone, message: answer.message, deleted: false });
      } else {
        this.problem = refusal(answer.code, answer.message);
        this.emit();
        this.readGaveUp(answer.code === SERVER_OUTDATED ? 'failed' : 'refused');
      }
      return;
    }

    const first = this.confirmed === null;
    const snapshot = { ...answer.snapshot, rowId: answer.snapshot.rowId ?? rowId ?? this.rowId };
    let changed = this.accept(snapshot, 'load');
    // The first snapshot ends whatever failure the reads before it showed.
    if (first && this.confirmed !== null && this.problem !== null) {
      this.problem = null;
      changed = true;
    }
    const buffered = this.buffered;
    this.buffered = null;
    if (buffered && !this.error && buffered.rowId === this.rowId) changed = this.accept(buffered, 'push') || changed;
    // A push of another incarnation that came during this read is kept for the read owed for it.
    else if (buffered && this.reloadAgain && buffered.rowId === this.reloadAgainRowId) this.buffered = buffered;
    this.endRead();
    if (changed && !this.error) this.emit();
    if (this.confirmed !== null && !this.error) this.settleStart({ outcome: 'confirmed', snapshot });
    this.pump();
  }

  // A read that answered with no snapshot, past every retry it had. While the instance has never been read, `retry`
  // reads it again: nothing else would, and every send waits for it.
  private readGaveUp(outcome: 'failed' | 'refused'): void {
    this.endRead();
    if (this.disposed || this.error) return;
    // A push opened the instance meanwhile: whoever waits for the start has it, and a queue a divergence held goes on.
    if (this.confirmed !== null) {
      this.settleStart({ outcome: 'confirmed', snapshot: this.confirmedSnapshot() });
      this.pump();
      return;
    }
    this.readFailed = outcome === 'failed';
    this.settleStart({ outcome, problem: this.problem! });
    this.notOpened();
  }

  // Nothing is opening the instance any more, so no send could ever go out: those queued settle NOT_READY, and so does
  // every send until a `retry` opens it.
  private notOpened(): void {
    this.unopened = true;
    this.pump();
  }

  private endRead(): void {
    this.reloading = false;
    this.reloadRowId = null;
    const rowId = this.reloadAgainRowId;
    this.reloadAgainRowId = null;
    if (this.reloadAgain && !this.disposed && !this.error) {
      this.reloadAgain = false;
      this.reload(rowId);
    }
    if (!this.reloading) {
      this.diverged = false;
      this.wake(this.readWaiters);
    }
  }

  // ── Ordering ───────────────────────────────────────────────────────────────────────────────────

  /**
   * Takes a server snapshot if it is newer than the one held; returns whether the view changed. A push of another
   * incarnation than the one held starts one read instead, and is kept until that read answers.
   */
  private accept(incoming: ServerSnapshot, source: 'push' | 'answer' | 'load'): boolean {
    const rowId = incoming.rowId ?? null;
    const otherIncarnation = rowId !== null && this.rowId !== null && rowId !== this.rowId;

    if (otherIncarnation && source !== 'load') {
      // The row was deleted and created again: its revisions restart, so they say nothing against the ones held. A read
      // already in flight for another incarnation (or for whatever the instance is, which answers without a rowId and
      // is taken for the one held) owes a read of this one once it answers.
      if (!this.reloading) this.reload(rowId);
      else if (this.reloadRowId !== rowId) {
        this.reloadAgain = true;
        this.reloadAgainRowId = rowId;
      }
      if (this.buffered === null || this.buffered.rowId !== rowId || !olderOrSame(incoming.revision, this.buffered.revision))
        this.buffered = { ...incoming, rowId };
      return false;
    }
    if (!otherIncarnation && olderOrSame(incoming.revision, this.revision)) {
      // A read of the revision held, asked for because an answer did not know the due time of its timed state,
      // brings the due time and nothing else.
      if (
        source === 'load' &&
        incoming.revision === this.revision &&
        this.dueAt === null &&
        typeof incoming.dueAt === 'string' &&
        this.confirmed?.state === incoming.state
      ) {
        this.dueAt = incoming.dueAt;
        return true;
      }
      return false;
    }

    const parsed = this.machine.rehydrate(
      JSON.stringify({
        machine: this.machine.id,
        version: this.machine.version,
        state: incoming.state,
        context: incoming.context,
      }),
      // The server applied every transition and checked the result, custom rules included; the twin holds no
      // handler for those, so it trusts them here and checks the shape and the built-in rules.
      { fromServer: true },
    );
    if (parsed.result !== 'ok') {
      // The server serves a snapshot this twin cannot read: the page was built for another version of the machine.
      this.stop({
        code: RefusalCode.ClientOutdated,
        message: `The server's snapshot is not one this client's machine can read (${parsed.code}): ${parsed.message}`,
      });
      return false;
    }

    // The due time is the server's, beside the snapshot: a value replaces the one held, and null clears it, in a
    // timed state too (the server stopped trying to fire it). An answer without the field (one that does not carry it,
    // or a replay the row has moved past, which cannot know it) keeps the one held only while the instance stays in
    // the state it was given for, as the server keeps a due time across writes that stay in a timed state; in any
    // other state it is not that state's, and a timed state is read once for it, so it is never shown without its
    // deadline for longer than one read.
    const sameState =
      !otherIncarnation && this.confirmed !== null && this.confirmed.state === parsed.snapshot.state;
    const timed = this.machine.core.definition.timers?.[parsed.snapshot.state] !== undefined;
    if (incoming.dueAt !== undefined) this.dueAt = incoming.dueAt;
    else if (sameState && this.dueAt !== null) {
      // Kept: the same state, and the answer does not know better.
    } else {
      this.dueAt = null;
      if (timed && source !== 'load') this.reload(null);
    }
    this.confirmed = parsed.snapshot;
    this.rowId = rowId ?? this.rowId;
    this.revision = incoming.revision;
    if (this.status === 'loading') this.status = 'ready';
    return true;
  }

  // ── Sending ────────────────────────────────────────────────────────────────────────────────────

  private enqueue(entry: Omit<QueuedEvent, 'settle'>): Promise<SendOutcome> {
    return new Promise<SendOutcome>((resolve) => {
      this.queue.push({ ...entry, settle: resolve });
      this.emit();
      this.pump();
    });
  }

  private pump(): void {
    if (this.unopened && this.confirmed === null && !this.disposed && !this.error) {
      const stranded = this.queue.splice(0);
      if (stranded.length === 0) return;
      this.emit();
      const problem = refusal(ClientProblemCode.NotReady, 'The machine has no instance to send to: its start or first read did not succeed.');
      for (const queued of stranded) queued.settle({ outcome: 'failed', problem });
      this.wake(this.idleWaiters);
      return;
    }
    if (this.sending || this.disposed || this.error || this.id === null || this.confirmed === null) return;
    if (this.diverged && this.reloading) return;
    const next = this.queue[0];
    if (!next) return;
    this.sending = true;

    if (next.request === null) {
      // An effect-bound event is sent without a prediction: what it leads to depends on the effect's result. So is one
      // that rests on a custom rule the twin cannot evaluate, rather than a guess the server would refuse.
      const predicted = !this.predicts(this.confirmed, next.trigger as TriggerOf<Spec>)
        ? null
        : this.machine.advance(
            this.confirmed,
            next.trigger as TriggerOf<Spec>,
            ...(next.input as InputArgs<Spec, TriggerOf<Spec>>),
          );
      let requestId: string;
      try {
        requestId = this.newRequestId();
      } catch (error) {
        // The page's minter failed: this event cannot go out under an id of its own, so it fails, sends nothing, and
        // the queue goes on.
        const why = error instanceof Error ? error.message : String(error);
        this.finish(next, {
          outcome: 'failed',
          problem: refusal(RefusalCode.InvalidRequestId, `The request id minter threw: ${why}`),
        });
        return;
      }
      const request: EventRequest = { id: this.id, trigger: next.trigger, requestId };
      if (next.input.length > 0) request.input = next.input[0];
      if (predicted?.outcome === 'transitioned') request.clientResult = this.machine.serialize(predicted.snapshot);
      next.request = request;
    }
    void this.deliver(next, next.request, 0);
  }

  private async deliver(entry: QueuedEvent, request: EventRequest, attempt: number): Promise<void> {
    let answer: EventResponse;
    try {
      answer = await this.server.event(request);
    } catch (error) {
      if (this.disposed || this.error) return;
      // Stopping settles this event, and everything queued after it, as stopped.
      if (this.endedBy(error)) return;
      this.lastFailed = request;
      this.problem = transportFailure(error);
      this.finish(entry, { outcome: 'failed', problem: this.problem });
      return;
    }
    if (this.disposed || this.error) return;

    if (answer.kind === 'ok') {
      this.accept(answer.snapshot, 'answer');
      // A confirmed event supersedes one that failed before it: resending that one now would apply it out of order.
      this.lastFailed = null;
      this.problem = null;
      this.finish(entry, { outcome: 'confirmed', snapshot: answer.snapshot });
      return;
    }

    switch (answer.code) {
      case CLIENT_OUTDATED:
        this.stop({ code: RefusalCode.ClientOutdated, message: answer.message });
        return;
      case SERVER_OUTDATED:
        if (attempt < this.retryDelays.length) {
          this.later(
            attempt,
            () => void this.deliver(entry, request, attempt + 1),
            () => undefined,
          );
          return;
        }
        this.lastFailed = request;
        this.problem = refusal(answer.code, answer.message);
        this.finish(entry, { outcome: 'failed', problem: this.problem });
        return;
      case CLIENT_DIVERGENCE:
        // The twin and the server disagree about this step: what the twin holds cannot be trusted, so read it again,
        // and send nothing more until that read has settled.
        this.reload(null);
        this.diverged = this.reloading;
        break;
    }
    this.problem = refusal(answer.code, answer.message);
    this.finish(entry, { outcome: 'refused', problem: this.problem });
  }

  private finish(entry: QueuedEvent, outcome: SendOutcome): void {
    const index = this.queue.indexOf(entry);
    if (index >= 0) this.queue.splice(index, 1);
    this.sending = false;
    this.emit();
    entry.settle(outcome);
    if (this.queue.length === 0) this.wake(this.idleWaiters);
    this.pump();
  }

  // ── Stopping and timing ────────────────────────────────────────────────────────────────────────

  private stop(error: ServerMachineError): void {
    if (this.error || this.disposed) return;
    this.error = error;
    this.status = 'stopped';
    this.close();
    for (const timer of this.timers) clearTimeout(timer);
    this.timers.clear();
    this.sending = false;
    const stranded = this.queue.splice(0);
    this.emit();
    for (const queued of stranded) queued.settle({ outcome: 'stopped', error });
    this.settleStart({ outcome: 'stopped', error });
    this.wake(this.idleWaiters);
    this.wake(this.readWaiters);
  }

  // Stops for good when the server says a rejection ends the controller; returns whether it did.
  private endedBy(error: unknown): boolean {
    let end: { code: string; message: string } | null | undefined;
    try {
      end = this.server.endedBy?.(error);
    } catch {
      end = null;
    }
    if (!end) return false;
    this.stop({ code: end.code, message: end.message });
    return true;
  }

  // Runs `next` after the attempt's delay, or `exhausted` at once when there is none left.
  private later(attempt: number, next: () => void, exhausted: () => void): void {
    if (attempt >= this.retryDelays.length) {
      exhausted();
      return;
    }
    const timer = setTimeout(() => {
      this.timers.delete(timer);
      if (!this.disposed && !this.error) next();
    }, this.retryDelays[attempt]);
    this.timers.add(timer);
  }

  private disposedOutcome(): { outcome: 'failed'; problem: Problem } {
    return { outcome: 'failed', problem: refusal(ClientProblemCode.Disposed, 'The controller was disposed before the server answered.') };
  }

  // A listener that throws is the page's bug, not the controller's: it must not leave a send unsettled or the queue
  // stuck, so each is called on its own and a throw is rethrown on a microtask, where the page's error handler sees it.
  private emit(): void {
    if (this.disposed) return;
    this.view = this.buildView();
    for (const listener of [...this.listeners]) {
      try {
        listener();
      } catch (error) {
        queueMicrotask(() => {
          throw error;
        });
      }
    }
  }

  private buildView(): ServerMachineView<Spec> {
    return {
      status: this.status,
      id: this.id,
      snapshot: this.predicted(),
      confirmed: this.confirmed,
      rowId: this.rowId,
      revision: this.revision,
      dueAt: this.dueAt,
      pending: this.queue.length > 0,
      problem: this.problem,
      error: this.error,
      unsaved: this.unsaved,
    };
  }

  // Whether the twin can tell what `trigger` leads to from `from`: not effect-bound, and with no edge that rests on a
  // custom rule it holds no handler for.
  private predicts(from: TypedSnapshot<Spec>, trigger: TriggerOf<Spec>): boolean {
    return !this.machine.isEffectBound(trigger) && this.machine.predicts(from.state, trigger);
  }

  // Whether every edge `trigger` may take from `state` rests on nothing the twin lacks but the time of the move.
  private clocked(state: string, trigger: string): boolean {
    return (ownMember(this.machine.core.definition.clocked ?? {}, state) ?? []).includes(trigger);
  }

  // What the twin shows `trigger` leads to from `from`: predicted with the device's clock when the edge reads the time.
  private shownAfter(
    from: TypedSnapshot<Spec>,
    trigger: TriggerOf<Spec>,
    input: readonly unknown[],
  ): TypedSnapshot<Spec> | null {
    if (this.machine.isEffectBound(trigger)) return null;
    if (this.clocked(from.state, trigger)) {
      const next = this.machine.core.advance(from, trigger, input[0], { now: this.now() });
      return next.outcome === 'transitioned' ? (next.snapshot as TypedSnapshot<Spec>) : from;
    }
    if (!this.machine.predicts(from.state, trigger)) return null;
    const next = this.machine.advance(from, trigger, ...(input as InputArgs<Spec, TriggerOf<Spec>>));
    return next.outcome === 'transitioned' ? next.snapshot : from;
  }

  // The confirmed snapshot with every pending event the twin allows applied in order, up to the first effect-bound
  // one or one that rests on a custom rule it cannot evaluate: what the page will show if the server agrees. An event the twin refuses leaves it as it is; the server still
  // decides.
  private predicted(): TypedSnapshot<Spec> | null {
    const confirmed = this.confirmed;
    if (!confirmed || this.status === 'stopped') return confirmed;
    let shown: TypedSnapshot<Spec> = confirmed;
    for (const queued of this.queue) {
      // Nothing is predicted through an effect-bound event, nor past it: what follows depends on the effect. Nor through
      // one that rests on a custom rule the twin cannot evaluate.
      const next = this.shownAfter(shown, queued.trigger as TriggerOf<Spec>, queued.input);
      if (next === null) break;
      shown = next;
    }
    return shown;
  }
}
