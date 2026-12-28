/**
 * A {@link MachineServer} over a host's typed `machines` root and its push (`<machine>Changed`): what
 * `ServerMachineController` and `useServerMachine` drive one instance through.
 *
 * Every operation is sent by the persisted id the host's manifest lists for it, with its values as variables, through
 * the same executor as {@link createMachineExecutor}; the change stream is subscribed by its persisted id over a
 * graphql-ws socket the page owns. The package does not depend on graphql-ws: any socket with its `subscribe` shape
 * will do, and {@link persistedMessageReplacer} is the `jsonMessageReplacer` that lets it send a persisted id.
 */
import { ClientProblemCode, RefusalCode, type ProblemCode } from '../results';
import type { MachineSpec, TypedMachine } from '../typed';
import type {
  EventResponse,
  GetResponse,
  MachineServer,
  ServerProblem,
  ServerSnapshot,
  StartResponse,
  StreamEndReason,
  StreamMessage,
} from '../server/serverController';
import { createMachineExecutor, isContext, isDueAt, isDueAtKnown, isRevision, knownDueAt, machineField, withoutNulls, type MachineDocument } from './machines';
import { createSnapshotClient, requireDelays, type HttpExecutorOptions, type SnapshotOutput } from './transport';

/** What a subscription delivers: one GraphQL result per event, as graphql-ws hands it to a sink. */
export interface SubscriptionSink {
  next(value: { data?: unknown; errors?: readonly { message: string; extensions?: Record<string, unknown> }[] }): void;
  error(error: unknown): void;
  complete(): void;
}

/**
 * The part of a graphql-ws `Client` this needs: `subscribe(payload, sink)`, returning the function that completes the
 * subscription, and `on(event, listener)`. A graphql-ws client is one; create it with
 * `jsonMessageReplacer: persistedMessageReplacer`.
 */
export interface PersistedSubscriptionSocket {
  subscribe(payload: { query: string; id: string; variables: Record<string, unknown> }, sink: SubscriptionSink): () => void;
  /**
   * Listens to the socket's `closed` and `connecting` events, returning the function that stops listening: a graphql-ws
   * client's `on`. A graphql-ws client that retries a closed socket by itself (`retryAttempts` above 0, as the
   * generated client's `Infinity`) subscribes the stream again without telling its sink, so the stream counts those
   * closes toward {@link MachineServerOptions.maxResubscribeAttempts} through these events. A socket without `on` is
   * taken: its stream counts only the ends its sink is told of, and one whose socket retries by itself is never lost.
   */
  on?(event: 'closed' | 'connecting', listener: (value: unknown) => void): () => void;
}

export interface MachineServerOptions extends HttpExecutorOptions {
  /** The machine the server drives; its id names its field under `machines`. */
  machine: TypedMachine<MachineSpec> | { id: string; version: number };
  /**
   * The machine's persisted documents, from the host's exported client manifest, its push (`changed`)
   * included. Each must be of this machine and of the IR its twin was generated from.
   */
  documents: readonly MachineDocument[];
  /**
   * The socket the change stream is subscribed over. The page owns it and parses its frames, so no limit here bounds
   * them: cap a frame's size on the socket itself, for a graphql-ws client by giving it a `webSocketImpl` that closes
   * the socket on a message larger than the page accepts.
   */
  socket: PersistedSubscriptionSocket;
  /**
   * Delays, in milliseconds, before subscribing again after a stream that ended without saying why (its host stopped,
   * or the socket gave up). Each wait is drawn uniformly between half the delay and the whole of it, so the pages a
   * host dropped together do not subscribe again together. The last delay repeats for as long as the stream is wanted, and the schedule starts over
   * once a stream has delivered a second snapshot (a reload push does not count): every new stream's first is the instance as it is then. A socket the host refused (a
   * close with 4401 or 4403), or a stream it refused with a GraphQL error coded `TRAX_AUTHORIZATION`,
   * `AUTH_NOT_AUTHENTICATED` or `AUTH_NOT_AUTHORIZED`, is not subscribed again: it ends the controller as
   * `UNAUTHENTICATED` or `FORBIDDEN`. A close reaches the stream only once the socket stops retrying it, and graphql-ws
   * retries a 4403 close, so give a graphql-ws socket {@link retryClosedSocket} as its `shouldRetry` or a 4403 never
   * ends it. Each is from 0 to 2^31 - 1 ms; any other throws when the server is built.
   */
  resubscribeDelays?: readonly number[];
  /**
   * How many times in a row a dropped stream is subscribed again without the new stream delivering anything (a
   * change, gone or a reload) before it ends as `lost`: an `ended` message coded `STREAM_LOST`, which stops the
   * controller. The count starts over each time a stream delivers one; a subscribe going out, or a stream the host
   * ends with errors before it delivers, does not start it over. {@link DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS} (5) when absent; `null` or `Infinity`
   * subscribes again for as long as the stream is wanted, and 0 ends it at the first drop. Any other value that is not
   * a whole number from 0 up throws when the server is built.
   */
  maxResubscribeAttempts?: number | null;
  /**
   * The codes of an error that ends the controller for good. A socket error whose `code` is one of them, or a stream
   * event or error whose first GraphQL error has one as its `extensions.code`, is not subscribed again: it reaches the
   * controller as `ended`. A request rejected with one (its `headers` threw it, say)
   * is not a transport failure that `retry` resends: `endedBy` names it. Either way the controller stops with that code
   * and the error's message. A generated client's server lists `CONNECTION_CHANGED`, which it refuses every request
   * and stream with once configureTrax was called again.
   */
  terminalStreamErrors?: readonly string[];
}

/**
 * The answer to `discard`. A discard of an instance already gone, or never the caller's, is `discarded` too. An answer
 * that does not say the instance was discarded, and gives no problem, is a `TRANSPORT_ERROR`. A request rejected with
 * one of {@link MachineServerOptions.terminalStreamErrors} is a problem with that code and the error's message.
 */
export type DiscardResponse =
  | { kind: 'discarded' }
  | ServerProblem
  | { kind: 'problem'; code: string & {}; message: string };

/** A {@link MachineServer} that can also discard an instance. */
export interface TypedMachineServer extends MachineServer {
  discard(id: string, requestId: string): Promise<DiscardResponse>;
}

/** The default delays before subscribing again after a stream ended without a reason. */
export const DEFAULT_RESUBSCRIBE_DELAYS: readonly number[] = [1000, 2000, 5000];

/** How many times in a row a dropped stream is subscribed again before it ends as `lost`, by default. */
export const DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS = 5;

/**
 * Leaves an empty `query` out of a graphql-ws message. graphql-ws requires a subscribe message to carry a document,
 * and a host that runs persisted documents refuses one beside an id, so the stream is subscribed with an empty one
 * and this replacer drops it. Pass it as the client's `jsonMessageReplacer`.
 */
export function persistedMessageReplacer(key: string, value: unknown): unknown {
  return key === 'query' && value === '' ? undefined : value;
}

/**
 * A resubscribe step's wait: drawn uniformly between half the step and the whole of it, so the clients a host restart
 * dropped together do not all subscribe again at the same moment.
 */
export const jittered = (step: number): number => step * (1 - Math.random() / 2);

// The message a stream for an outdated client ends with: the host turns this version of the machine away.
const OUTDATED: StreamMessage = { type: 'client-outdated', reason: 'refused' };

// The most resubscribes in a row the options allow: Infinity for null or Infinity, the default when absent.
const mostAttemptsOf = (given: number | null | undefined): number => {
  if (given === undefined) return DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS;
  if (given === null || given === Infinity) return Infinity;
  if (typeof given !== 'number' || !Number.isInteger(given) || given < 0)
    throw new Error(
      `maxResubscribeAttempts must be a whole number from 0 up, null or Infinity, not ${String(given)}.`,
    );
  return given;
};

/** The operation a machine's push document is registered under. */
const CHANGED = 'changed';
const CLIENT_OUTDATED = RefusalCode.ClientOutdated;
const NOT_FOUND = RefusalCode.NotFound;

/** The close codes a host turns a caller away with, and the code the controller stops with for each. */
export const REFUSED_CLOSES: ReadonlyMap<number, string> = new Map([
  [4401, RefusalCode.Unauthenticated],
  [4403, RefusalCode.Forbidden],
]);

/**
 * Whether a graphql-ws client opens a closed socket again: after any close but 4401 or 4403, the host turning the
 * caller away, which a retry gets again. Anything that is not a close event is not retried, as graphql-ws's own default
 * does. graphql-ws gives up on 4401 by itself but retries 4403 for as long as `retryAttempts` allows, so a socket with
 * `retryAttempts: Infinity` never hands the stream the 4403 that ends it as `FORBIDDEN`. Pass this as the client's
 * `shouldRetry`.
 */
export function retryClosedSocket(error: unknown): boolean {
  if (typeof error !== 'object' || error === null || !('reason' in error)) return false;
  const code = (error as { code?: unknown }).code;
  return typeof code === 'number' && !REFUSED_CLOSES.has(code);
}

/**
 * The code and message a socket error ends the stream with when the host refused the socket (a close with 4401 or
 * 4403, which graphql-ws hands the sink as the close event), or null. Subscribing again would get the same answer.
 */
const refusedOf = (error: unknown): { code: string; message: string } | null => {
  const close = (error as { code?: unknown } | null)?.code;
  if (typeof close !== 'number') return null;
  const code = REFUSED_CLOSES.get(close);
  if (code === undefined) return null;
  const reason = (error as { reason?: unknown }).reason;
  const said = typeof reason === 'string' && reason !== '' ? ` ${reason}` : '';
  return { code, message: `The host refused the socket: ${close}${said}.` };
};

/**
 * The GraphQL error codes a host refuses a subscription with, and the code the controller stops with for each. A host
 * answers them per operation (an expired token, an anonymous socket it acknowledged), so subscribing again would get
 * the same answer.
 */
const REFUSED_ERRORS: ReadonlyMap<string, string> = new Map([
  ['TRAX_AUTHORIZATION', RefusalCode.Forbidden],
  ['AUTH_NOT_AUTHENTICATED', RefusalCode.Unauthenticated],
  ['AUTH_NOT_AUTHORIZED', RefusalCode.Forbidden],
]);

type GraphQLErrors = readonly { message?: unknown; extensions?: Record<string, unknown> }[];

// The first GraphQL error's code and message, or null when it has no code.
const firstErrorOf = (errors: GraphQLErrors | undefined): { code: string; message: string } | null => {
  const error = errors?.[0];
  const code = error?.extensions?.code;
  if (typeof code !== 'string') return null;
  return { code, message: typeof error!.message === 'string' && error!.message !== '' ? error!.message : code };
};

interface MachineChange {
  rowId?: number | null;
  revision?: number | null;
  state?: string | null;
  context?: Record<string, unknown> | null;
  dueAt?: string | null;
  dueAtKnown?: boolean | null;
  gone?: boolean | null;
  reload?: boolean | null;
  problem?: { code: ProblemCode; message: string } | null;
}

// Whether a push that is neither gone nor a reload carries a snapshot a host wrote: a state, a revision to order it
// by, a due time and a context that is an object. A push without a revision cannot be ordered against the answers.
const isPushedSnapshot = (
  change: MachineChange,
): change is MachineChange & { state: string; revision: number; context?: Record<string, unknown> | null } =>
  typeof change.state === 'string' &&
  isRevision(change.revision) &&
  isDueAt(change.dueAt) &&
  isDueAtKnown(change.dueAtKnown) &&
  (change.context == null || isContext(change.context));

const problemOf = (problem: { code: ProblemCode; message: string }): ServerProblem => ({
  kind: 'problem',
  code: problem.code,
  message: problem.message,
});

// The executor's answer, which carries the snapshot as the twin's JSON, as the controller's server snapshot.
const snapshotOf = (output: SnapshotOutput): ServerSnapshot => {
  const parsed = JSON.parse(output.snapshot!) as { state: string; context: Record<string, unknown> };
  // A due time the answer does not carry, or says it cannot know, stays absent, so the controller tells it from null
  // (no timer, or the server cleared it). A revision the store does not record stays null: it is not revision 0, which
  // would order every later answer below it.
  return {
    revision: output.revision ?? null,
    state: parsed.state,
    context: parsed.context,
    ...(output.dueAt === undefined ? {} : { dueAt: output.dueAt }),
  };
};

const answered = (output: SnapshotOutput): { kind: 'ok'; snapshot: ServerSnapshot } | ServerProblem => {
  if (output.problem) return problemOf(output.problem);
  if (output.snapshot == null) throw new Error('The server answered without a snapshot or a problem.');
  return { kind: 'ok', snapshot: snapshotOf(output) };
};

/**
 * Builds the {@link MachineServer} for one exposed machine. A refusal resolves as a problem; a GraphQL error other
 * than `CLIENT_OUTDATED` or `SERVER_OUTDATED`, or a failed request, rejects, which the controller reports as a
 * transport failure.
 *
 * The stream maps each push event onto the controller's messages: a snapshot (with its incarnation as
 * `rowId`), `gone` for a deleted or expired instance, `gone` with `notFound` for one the server will not let the caller
 * watch (the answer it gives a missing id), `CLIENT_OUTDATED`, and `reconnected` when the server asks for a reload or
 * sends a push no host writes (one that is not an object, or whose revision, due time, `gone`, state or context is
 * malformed), and `ended` for a socket the host
 * refused (closed with 4401, `UNAUTHENTICATED`, or 4403, `FORBIDDEN`), a stream it refused with a GraphQL error coded
 * `TRAX_AUTHORIZATION` or `AUTH_NOT_AUTHORIZED` (`FORBIDDEN`) or `AUTH_NOT_AUTHENTICATED` (`UNAUTHENTICATED`), or a
 * socket error or GraphQL error whose code is one of {@link MachineServerOptions.terminalStreamErrors}; a request rejected with one of those codes is named by `endedBy`, so
 * the controller stops on it as well. A stream that ends any other way is subscribed again after {@link MachineServerOptions.resubscribeDelays}; the new stream's first
 * event is the instance as it is then, so nothing written meanwhile is lost and nothing is read again.
 * @see https://traxsharp.net/docs/sdk-reference/statemachine-api/typescript-package#talking-to-a-server
 */
export function createMachineServer(endpoint: string, options: MachineServerOptions): TypedMachineServer {
  const { machine, documents, socket } = options;
  const changed = documents.find((d) => d.operation === CHANGED);
  if (!changed)
    throw new Error(
      `The documents of '${machine.id}' have no ${CHANGED} document. Export them again from the host's manifest.`,
    );
  // The push is the machine's own subscription field: `topic-map` is `topicMapChanged`.
  const pushField = `${machineField(machine.id)}Changed`;
  requireDelays(options.resubscribeDelays, 'resubscribeDelays');
  const delays = options.resubscribeDelays?.length ? options.resubscribeDelays : DEFAULT_RESUBSCRIBE_DELAYS;
  const most = mostAttemptsOf(options.maxResubscribeAttempts);
  const terminal = new Set(options.terminalStreamErrors ?? []);
  // The code and message of a socket error the caller marked terminal, or null for one to subscribe again after.
  const terminalOf = (error: unknown): { code: string; message: string } | null => {
    const code = (error as { code?: unknown } | null)?.code;
    if (typeof code !== 'string' || !terminal.has(code)) return null;
    const message = (error as { message?: unknown }).message;
    return { code, message: typeof message === 'string' && message !== '' ? message : code };
  };
  // How GraphQL errors on the stream end it for good: a refusal the host answers per operation, or a code the caller
  // marked terminal. Null for any other, which is subscribed again.
  const endOfErrors = (errors: GraphQLErrors | undefined): { code: string; message: string } | null => {
    const first = firstErrorOf(errors);
    if (!first) return null;
    const refused = REFUSED_ERRORS.get(first.code);
    if (refused !== undefined) return { code: refused, message: `The host refused the stream: ${first.message}` };
    return terminal.has(first.code) ? first : null;
  };
  const client = createSnapshotClient(
    createMachineExecutor(endpoint, {
      fetch: options.fetch,
      headers: options.headers,
      allowInsecureTransport: options.allowInsecureTransport,
      maxResponseSize: options.maxResponseSize,
      requestTimeout: options.requestTimeout,
      machines: [{ machine, documents }],
    }),
  );

  const start = async (input: unknown, requestId: string): Promise<StartResponse> => {
    const output = await client.start(machine.id, requestId, {
      input: input === undefined ? undefined : JSON.stringify(input),
    });
    const result = answered(output);
    if (result.kind === 'problem') return result;
    if (!output.id) throw new Error('The server started an instance without answering its id.');
    return { kind: 'started', id: output.id, snapshot: result.snapshot };
  };

  const event: MachineServer['event'] = async (request): Promise<EventResponse> =>
    answered(
      await client.advance(machine.id, request.id, request.trigger, {
        input: request.input === undefined ? undefined : JSON.stringify(request.input),
        requestId: request.requestId,
        clientResult: request.clientResult,
      }),
    );

  const get = async (id: string): Promise<GetResponse> => answered(await client.load(machine.id, id));

  // Total, as every operation a page calls itself is: a request the transport failed is a TRANSPORT_ERROR, not a throw.
  // A rejection with a terminal code keeps its code, so the page can tell this server will refuse everything now.
  const discard = async (id: string, requestId: string): Promise<DiscardResponse> => {
    let output: Awaited<ReturnType<typeof client.discard>>;
    try {
      output = await client.discard(machine.id, id, requestId);
    } catch (error) {
      const ended = terminalOf(error);
      if (ended) return { kind: 'problem', ...ended };
      return {
        kind: 'problem',
        code: ClientProblemCode.TransportError,
        message: error instanceof Error ? error.message : 'The server could not be reached.',
      };
    }
    if (output.problem) return problemOf(output.problem);
    // An answer that is null, or says nothing was discarded and gives no problem, does not say the instance is gone.
    if (output.discarded !== true)
      return {
        kind: 'problem',
        code: ClientProblemCode.TransportError,
        message: 'The server answered the discard without saying the instance was discarded.',
      };
    return { kind: 'discarded' };
  };

  const subscribe = (id: string, onMessage: (message: StreamMessage) => void): (() => void) => {
    let wanted = true;
    let attempt = 0;
    // Resubscribes since a stream last delivered a change, gone or a reload; past `most`, the stream is lost.
    let tries = 0;
    let unsubscribe: (() => void) | null = null;
    let timer: ReturnType<typeof setTimeout> | null = null;
    // A close of the socket the stream is subscribed over, counted as a try: the socket opens again by itself and
    // subscribes the stream again without telling its sink. Set until the socket starts connecting again, so an end the
    // same close hands the sink is not counted a second time.
    let closeCounted = false;
    // Set while the stream lets go of its subscription to subscribe again: graphql-ws closes a socket nothing holds with
    // 1000, and that close is the stream's own, not a drop. A socket another stream still holds stays open, so it is
    // cleared when a socket next closes or starts connecting.
    let releasing = false;
    // What a close of the socket does to the stream that is subscribed now; nothing between streams.
    let onClosed: (() => void) | null = null;
    const listening = [
      socket.on?.('closed', (event) => {
        const code = (event as { code?: unknown } | null)?.code;
        const own = releasing && code === 1000;
        releasing = false;
        // A close with 4401 or 4403 is the host turning the caller away: the sink is handed it and ends the stream as
        // refused, so it is not a try.
        if (!own && !(typeof code === 'number' && REFUSED_CLOSES.has(code))) onClosed?.();
      }),
      socket.on?.('connecting', () => {
        closeCounted = false;
        releasing = false;
      }),
    ];

    const open = () => {
      timer = null;
      if (!wanted) return;
      // Whether this stream ended for good (the instance is gone, or this client is outdated), or delivered anything.
      let ended = false;
      // The snapshots this stream delivered. Its first is the instance as it is when it opens, which every new stream
      // sends, so only a second says the stream held and the backoff starts over.
      let pushes = 0;
      const deliver = (message: StreamMessage) => {
        if (!wanted || ended) return;
        // A change, gone or a reload delivered: the stream held, so the drops in a row are counted again from zero. A
        // `next` with only errors delivers none of them, and does not.
        if (message.type === 'snapshot' || message.type === 'gone' || message.type === 'reconnected') tries = 0;
        if (message.type === 'gone' || message.type === 'client-outdated' || message.type === 'ended') {
          ended = true;
          if (message.type === 'ended') {
            const close = unsubscribe;
            unsubscribe = null;
            close?.();
          }
        }
        onMessage(message);
      };
      const lost = () =>
        deliver({
          type: 'ended',
          code: ClientProblemCode.StreamLost,
          message: `The stream was lost: it could not be subscribed again after ${tries} tries.`,
          reason: 'lost',
        });
      // The socket closed under the stream: the socket subscribes it again by itself, which is a try; or, past the most,
      // the stream is lost.
      onClosed = () => {
        if (!wanted || ended) return;
        if (tries >= most) return lost();
        tries++;
        closeCounted = true;
      };
      const again = () => {
        if (!wanted || ended) return;
        // The close that ended this stream was counted when the socket closed; this is the try it counted.
        if (closeCounted) closeCounted = false;
        else if (tries >= most) return lost();
        else tries++;
        ended = true;
        const close = unsubscribe;
        unsubscribe = null;
        releasing = close !== null;
        close?.();
        const step = delays[Math.min(attempt, delays.length - 1)];
        attempt++;
        timer = setTimeout(reopen, jittered(step));
      };
      const endOf = (end: { code: string; message: string }, reason: StreamEndReason = 'refused') =>
        deliver({ type: 'ended', ...end, reason });

      unsubscribe = socket.subscribe(
        { query: '', id: changed.id, variables: { id } },
        {
          next: (value) => {
            const error = value.errors?.[0];
            if (error) {
              const end = endOfErrors(value.errors);
              if (error.extensions?.code === CLIENT_OUTDATED) deliver(OUTDATED);
              else if (end) endOf(end);
              else again();
              return;
            }
            const pushed = (value.data as Record<string, unknown> | null | undefined)?.[pushField];
            // A push no host wrote is dropped, and the instance read again: whatever the host wrote then is not known.
            if (!isContext(pushed)) return deliver({ type: 'reconnected' });
            const change = pushed as MachineChange;
            // A problem is null or an object with a code; anything else no host wrote.
            const problem: unknown = change.problem;
            if (problem != null && (!isContext(problem) || typeof problem.code !== 'string'))
              return deliver({ type: 'reconnected' });
            // A rowId is a whole number, as a host serves a GraphQL Long, or null; past 2^53 - 1 a double does not
            // tell it from its neighbours, so no host's rowId reads as one.
            if (change.rowId != null && !Number.isSafeInteger(change.rowId)) return deliver({ type: 'reconnected' });
            if (change.problem) {
              if (change.problem.code === CLIENT_OUTDATED) deliver(OUTDATED);
              else if (change.problem.code === NOT_FOUND) deliver({ type: 'gone', notFound: true, reason: 'completed' });
              else again();
              return;
            }
            if (change.gone != null && typeof change.gone !== 'boolean') return deliver({ type: 'reconnected' });
            if (change.gone) return deliver({ type: 'gone', reason: 'completed' });
            if (change.reload != null && change.reload !== false) return deliver({ type: 'reconnected' });
            if (!isPushedSnapshot(change)) return deliver({ type: 'reconnected' });
            // A context no store could have written (nested deeper than a stored snapshot may) is malformed too.
            let context: Record<string, unknown>;
            try {
              context = withoutNulls(change.context ?? {}) as Record<string, unknown>;
            } catch {
              return deliver({ type: 'reconnected' });
            }
            if (++pushes === 2) attempt = 0;
            deliver({
              type: 'snapshot',
              snapshot: {
                rowId: change.rowId == null ? null : String(change.rowId),
                revision: change.revision,
                state: change.state,
                context,
                dueAt: knownDueAt(change),
              },
            });
          },
          error: (error) => {
            // graphql-ws hands an `error` message's errors to the sink as the array itself.
            const errors = Array.isArray(error) ? (error as GraphQLErrors) : undefined;
            if (firstErrorOf(errors)?.code === CLIENT_OUTDATED) return deliver(OUTDATED);
            const end = refusedOf(error) ?? terminalOf(error) ?? endOfErrors(errors);
            if (end) endOf(end);
            else again();
          },
          complete: again,
        },
      );
    };

    // Subscribes again after a delay. A socket whose subscribe throws (one the page disposed) has no stream to follow:
    // the stream ends as failed rather than throwing from a timer.
    const guarded = (again: boolean) => {
      try {
        open();
      } catch (error) {
        if (!wanted) return;
        wanted = false;
        const said = error instanceof Error ? error.message : String(error);
        onMessage({
          type: 'ended',
          code: ClientProblemCode.TransportError,
          message: `The stream could not be subscribed${again ? ' again' : ''}: the socket's subscribe threw: ${said}`,
          reason: 'failed',
        });
      }
    };
    const reopen = () => guarded(true);

    // The first subscribe is guarded as each later one is: a socket that throws ends the stream as failed.
    guarded(false);
    return () => {
      wanted = false;
      for (const stop of listening) stop?.();
      if (timer !== null) clearTimeout(timer);
      unsubscribe?.();
    };
  };

  return { start, event, get, discard, subscribe, endedBy: terminalOf };
}
