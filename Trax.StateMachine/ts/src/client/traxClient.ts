// The runtime a generated client (`trax client`) binds to: where the host is, the one socket every push shares, sending
// a persisted document by its id, following a pushed one, and each machine's server over the connection. A generated
// `client.g.ts` makes one with createTraxClient and re-exports its functions, so the transport is fixed here, in the
// package, rather than copied into every app.
//
// The package does not depend on graphql-ws: the generated module passes graphql-ws's `createClient` in, and the
// socket is made with it on first use.

import type { MachineSpec, TypedMachine } from '../typed';
import {
  persistedMessageReplacer,
  retryClosedSocket,
  createMachineServer,
  type PersistedSubscriptionSocket,
  type SubscriptionSink,
  type TypedMachineServer,
} from './machineServer';
import type { MachineDocument } from './machines';
import {
  DEFAULT_MAX_RESPONSE_SIZE,
  DEFAULT_REQUEST_TIMEOUT,
  readBounded,
  requireMaxResponseSize,
  requireNoRedirect,
  requireRequestTimeout,
  requireSecureEndpoint,
  withRequestTimeout,
} from './transport';

/**
 * Where the host is, and what each request carries. Nothing here is generated: the app gives it at run time. Give the
 * `hub`, or both `url` and `socketUrl`.
 */
export interface TraxConnection {
  /**
   * The hub's address (`https://shop.example.com`, `http://localhost:5080`), from which the GraphQL endpoint
   * (`<hub>/trax/graphql`) and its socket (the same over `wss:`, or `ws:` for an `http:` hub) are derived. An absolute
   * `http:` or `https:` address with no query or fragment; not given with `url` or `socketUrl`.
   */
  hub?: string;
  /** The GraphQL endpoint (`https://api.example.com/trax/graphql`), when the hub is not given. */
  url?: string;
  /** The GraphQL socket (`wss://api.example.com/trax/graphql`), for a machine's push, when the hub is not given. */
  socketUrl?: string;
  /**
   * The bearer token, or a function read per request and per socket so a rotating token stays fresh: each request
   * carries it as `Authorization: Bearer <token>`, and the socket sends it as `authToken` in `connection_init`, beside
   * whatever `headers` and `connectionParams` give.
   */
  token?: string | (() => string);
  /** The headers each request carries, read per request so a rotating token stays fresh. */
  headers?: () => Record<string, string>;
  /** What the socket sends in `connection_init`: a browser cannot set headers on a socket. */
  connectionParams?: () => Record<string, unknown> | Promise<Record<string, unknown>>;
  /**
   * The signed-in user's id. A remembered machine is kept under it, so a browser two people sign in to never opens
   * one's instance for the other, and a start in flight is never sent again as another user. Given here, with the
   * headers, so the two cannot disagree for a render.
   */
  user?: string;
  /**
   * Lets the client send to an absolute `http:` url, or open a `ws:` socketUrl, on a host that is not loopback. Only
   * for a trusted network: the headers and connectionParams would travel in cleartext. Off by default, and every train
   * function, machine server and socket refuses such a url.
   */
  allowInsecureTransport?: boolean;
  /**
   * The most bytes of an answer a train function or machine server reads before it refuses it, a positive whole
   * number. 16 MiB when not given; configureTrax refuses anything else.
   */
  maxResponseBytes?: number;
  /**
   * How long one request of a train function or machine server may take, in milliseconds, from sending it to the last
   * byte of its answer; 30 seconds when not given, `Infinity` to wait as long as the host takes. A request past it is
   * aborted and fails. configureTrax refuses anything else that is not a positive number up to 2^31 - 1.
   */
  requestTimeout?: number;
}

/** A connection as configureTrax took it: the endpoint and socket derived from the hub, and the token in the headers. */
export type ResolvedTraxConnection = TraxConnection & { url: string; socketUrl: string };

/** A train operation the host refused: `code` is its `extensions.code` (`CLIENT_OUTDATED`, `TRAX_AUTHORIZATION`, ...). */
export class TraxOperationError extends Error {
  readonly code: string | undefined;

  constructor(code: string | undefined, message: string) {
    super(message);
    this.name = 'TraxOperationError';
    this.code = code;
  }
}

/** What the socket is made with: graphql-ws's `ClientOptions`, as far as this runtime sets them. */
export interface TraxSocketOptions {
  url: string;
  connectionParams?: () => Record<string, unknown> | Promise<Record<string, unknown>>;
  lazy: boolean;
  retryAttempts: number;
  shouldRetry: (error: unknown) => boolean;
  jsonMessageReplacer: (key: string, value: unknown) => unknown;
}

/** The socket every push shares: a graphql-ws `Client`. */
export interface TraxSocket extends PersistedSubscriptionSocket {
  dispose(): void | Promise<void>;
}

/** What makes the socket: graphql-ws's `createClient`. */
export type TraxSocketFactory = (options: TraxSocketOptions) => TraxSocket;

/** The persisted documents a machine's client sends: one IR hash for all of them, and each one's id and variables. */
export interface MachineDocuments {
  /** The machine's id (`topic-map`). */
  machine: string;
  /** The hash of the IR the documents were generated for, which the twin's `irHash` must equal. */
  irHash: string;
  /** Each document: its operation, its persisted id, and the variables it declares (or its text, which declares them). */
  documents: readonly { operation: string; id: string; variables?: readonly string[]; document?: string }[];
}

/**
 * One generated client's connection: configureTrax and what reads it. Each `createTraxClient` holds its own, so two
 * generated clients in one app never share a socket or a user.
 */
export interface TraxClient {
  /**
   * Tells the client where the host is and who is signed in. Call it before any hook or train function runs, and
   * again when the connection changes (another user signs in): the socket is closed, a machine's server made before
   * refuses to send, every machine's server is made anew on its next use, and every mounted machine hook renders again
   * onto it.
   */
  configureTrax(next: TraxConnection): void;
  /** How many times configureTrax was called: a machine's server made under an earlier count is made again. */
  traxGeneration(): number;
  /** Calls `listener` after each configureTrax, until the function it returns is called. The hooks render on it. */
  subscribeTrax(listener: () => void): () => void;
  /** The connection, or a refusal naming what to call. */
  traxConnection(): ResolvedTraxConnection;
  /** The one socket every push shares, opened with the first subscription. */
  traxSocket(): TraxSocket;
  /** Sends a persisted document by its id, never its text, and returns the field at `path` of its answer. */
  sendDocument<T>(id: string, variables: Record<string, unknown>, path: readonly string[]): Promise<T>;
  /**
   * Subscribes to a persisted document by its id over the socket, handing `onValue` the field `field` of each frame,
   * then `onEnd()` once the host completes the stream or `onEnd(error)` when it refused it. When configureTrax is
   * called while it is open, its socket closes and `onEnd` gets a TraxOperationError coded `CONNECTION_CHANGED`
   * (`what` completes its message: `configureTrax was called while <what>.`). Returns the function that stops it.
   */
  followDocument<T>(
    id: string,
    variables: Record<string, unknown>,
    field: string,
    onValue: (value: T) => void,
    onEnd: ((error?: unknown) => void) | undefined,
    what: string,
  ): () => void;
  /**
   * The server of a machine over the connection: the same one until configureTrax is called again, then a new one. A
   * server made before refuses every request and stream with a TraxOperationError (`CONNECTION_CHANGED`).
   */
  machineServer<Spec extends MachineSpec>(machine: TypedMachine<Spec>, documents: MachineDocuments): () => TypedMachineServer;
}

/**
 * Refuses a socket URL whose traffic would be in cleartext: `wss:` is accepted, `ws:` only to a loopback host
 * (`localhost`, `127.0.0.0/8`, `::1`) or to the origin of a page that was itself served over `http:`, and anything that
 * is not an absolute `ws:` or `wss:` URL is refused. `allowInsecure` lifts the refusal, for a network you trust. A page
 * that builds its own graphql-ws client calls it on the URL first. The URL is read as text, not through `URL`, whose
 * getters throw on React Native; a `ws:` host spelled any way but the plain one is refused.
 */
export function requireSecureSocket(socketUrl: string, allowInsecure: boolean | undefined): void {
  const bare = socketUrl.replace(/[\t\n\r]/g, '').replace(/^[\x00-\x20]+/, '');
  const scheme = /^([a-z][a-z0-9+.-]*):/i.exec(bare)?.[1].toLowerCase();
  if (scheme === undefined) throw new Error('The socket URL is not an absolute ws:// or wss:// URL.');
  const authority = bare.replace(/^[a-z][a-z0-9+.-]*:[\\/]*/i, '').split(/[/\\?#]/)[0];
  const shown = `${scheme}://${authority.slice(authority.lastIndexOf('@') + 1)}`;
  if (scheme !== 'ws' && scheme !== 'wss') throw new Error(`The socket URL ${shown} is not a ws:// or wss:// URL.`);
  const loopback =
    /^[a-z][a-z0-9+.-]*:\/\/(localhost|127(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}|\[::1\])(:\d{1,5})?([/?#]|$)/i;
  if (allowInsecure || scheme === 'wss' || loopback.test(bare)) return;
  // A page's own origin is trusted as a relative url is; outside a browser there is no page.
  const page = (globalThis as { location?: { protocol: string; host: string } }).location;
  const host = /^ws:\/\/([^/\\?#@]+)([/?#]|$)/i.exec(bare)?.[1].toLowerCase();
  if (page?.protocol === 'http:' && host !== undefined && host === page.host.toLowerCase()) return;
  throw new Error(
    `The socket ${shown} is not over TLS, so whatever authenticates the client would travel in cleartext. Use wss://, a loopback host, or set allowInsecureTransport when the network is trusted.`,
  );
}

/**
 * The connection with its endpoint and socket derived from the hub and its token added to the headers and the socket's
 * parameters, or a refusal of one that names no host, or names it twice.
 */
function resolveConnection(next: TraxConnection): ResolvedTraxConnection {
  let { url, socketUrl } = next;
  if (next.hub !== undefined) {
    if (url !== undefined || socketUrl !== undefined)
      throw new Error('Give configureTrax the hub, or url and socketUrl, not both.');
    // Trailing slashes cut by hand: a /\/+$/ regex restarts at every slash and slows down on a long run of them.
    let end = next.hub.length;
    while (end > 0 && next.hub.charCodeAt(end - 1) === 0x2f) end--;
    const hub = next.hub.slice(0, end);
    const scheme = /^(https?):\/\/[^/?#\\]/i.exec(hub)?.[1].toLowerCase();
    if (scheme === undefined || /[?#\s]/.test(hub))
      throw new Error('The hub is not an absolute http:// or https:// address with no query or fragment.');
    url = `${hub}/trax/graphql`;
    socketUrl = `${scheme === 'https' ? 'wss' : 'ws'}${hub.slice(scheme.length)}/trax/graphql`;
  }
  if (url === undefined || socketUrl === undefined)
    throw new Error('Give configureTrax the hub, or both url and socketUrl.');
  const { token } = next;
  if (token === undefined) return { ...next, url, socketUrl };
  const tokenOf = typeof token === 'function' ? token : () => token;
  const { headers, connectionParams } = next;
  return {
    ...next,
    url,
    socketUrl,
    headers: () => ({ ...headers?.(), Authorization: `Bearer ${tokenOf()}` }),
    connectionParams: async () => ({ ...(await connectionParams?.()), authToken: tokenOf() }),
  };
}

type Answer = { data?: Record<string, unknown> | null; errors?: { message: string; extensions?: { code?: string } }[] };

const changedError = (message: string) => new TraxOperationError('CONNECTION_CHANGED', message);

/**
 * A generated client's runtime over the socket `createSocket` makes (graphql-ws's `createClient`). Nothing is sent
 * until configureTrax names the host.
 */
export function createTraxClient(createSocket: TraxSocketFactory): TraxClient {
  let connection: ResolvedTraxConnection | null = null;
  let socket: TraxSocket | null = null;
  let generation = 0;
  const listeners = new Set<() => void>();

  const traxConnection = (): ResolvedTraxConnection => {
    if (!connection) throw new Error('Call configureTrax({ hub }) before using the generated client.');
    return connection;
  };
  const traxGeneration = () => generation;

  const traxSocket = (): TraxSocket => {
    const { socketUrl, connectionParams, allowInsecureTransport } = traxConnection();
    if (socket) return socket;
    requireSecureSocket(socketUrl, allowInsecureTransport);
    return (socket = createSocket({
      url: socketUrl,
      connectionParams,
      lazy: true,
      retryAttempts: Number.POSITIVE_INFINITY,
      // A 4403 close reaches the stream, which stops as FORBIDDEN, rather than being retried forever.
      shouldRetry: retryClosedSocket,
      jsonMessageReplacer: persistedMessageReplacer,
    }));
  };

  return {
    configureTrax(next) {
      if (next.requestTimeout !== undefined) requireRequestTimeout(next.requestTimeout);
      if (next.maxResponseBytes !== undefined) requireMaxResponseSize(next.maxResponseBytes);
      connection = resolveConnection(next);
      generation += 1;
      const closing = socket;
      socket = null;
      void closing?.dispose();
      for (const listener of [...listeners]) listener();
    },
    traxGeneration,
    subscribeTrax(listener) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    traxConnection,
    traxSocket,
    sendDocument: async (id, variables, path) => send(traxConnection(), id, variables, path),
    followDocument(id, variables, field, onValue, onEnd, what) {
      const at = generation;
      // A stream ended by configureTrax closing its socket says so, rather than reading as the stream's end.
      const end = (error?: unknown) =>
        onEnd?.(at === generation ? error : changedError(`configureTrax was called while ${what}.`));
      // Set once a frame has ended the stream (a refusal, or neither data nor an error), which then says nothing more.
      let failed = false;
      const fail = (error: TraxOperationError) => {
        failed = true;
        stop();
        end(error);
      };
      const sink: SubscriptionSink = {
        next: (result) => {
          if (failed) return;
          const error = result.errors?.[0];
          if (error) fail(new TraxOperationError(error.extensions?.code as string | undefined, error.message));
          else if (typeof result.data === 'object' && result.data !== null)
            onValue((result.data as Record<string, unknown>)[field] as never);
          else fail(new TraxOperationError(undefined, 'The host sent a frame with neither data nor an error.'));
        },
        error: (error) => {
          if (!failed) end(error);
        },
        complete: () => {
          if (!failed) end();
        },
      };
      const stop = traxSocket().subscribe({ query: '', id, variables }, sink);
      return stop;
    },
    machineServer(machine, documents) {
      const list = machineDocuments(machine.id, documents);
      let server: TypedMachineServer | null = null;
      let made = -1;
      return () => {
        const at = generation;
        if (server !== null && made === at) return server;
        const current = traxConnection();
        const shared = traxSocket();
        const changed = () => changedError('configureTrax was called since this server was made: nothing is sent on it.');
        server = createMachineServer(current.url, {
          // The headers of the connection this server was made on, and only while it is the current one.
          headers: () => {
            if (at !== generation) throw changed();
            return current.headers?.() ?? {};
          },
          allowInsecureTransport: current.allowInsecureTransport,
          maxResponseSize: current.maxResponseBytes,
          requestTimeout: current.requestTimeout,
          machine,
          documents: list,
          // A stream refused below ends for good: the controller stops with it instead of subscribing again.
          terminalStreamErrors: ['CONNECTION_CHANGED'],
          socket: {
            subscribe: (payload, sink) => {
              if (at === generation) return shared.subscribe(payload, sink);
              queueMicrotask(() => sink.error(changed()));
              return () => {};
            },
          },
        });
        made = at;
        return server;
      };
    },
  };
}

// The documents as createMachineServer takes them, each with the machine's one IR hash. A document of another machine
// is refused here, as the server would refuse it.
function machineDocuments(machine: string, documents: MachineDocuments): MachineDocument[] {
  if (documents.machine !== machine)
    throw new Error(`The documents are of '${documents.machine}', not of the machine '${machine}'.`);
  return documents.documents.map((d) => ({
    id: d.id,
    machine,
    operation: d.operation,
    irHash: documents.irHash,
    ...(d.variables === undefined ? {} : { variables: d.variables }),
    ...(d.document === undefined ? {} : { document: d.document }),
  }));
}

// One request and the whole of its answer, under the request timeout; then its field at `path`.
async function send<T>(
  connection: ResolvedTraxConnection,
  id: string,
  variables: Record<string, unknown>,
  path: readonly string[],
): Promise<T> {
  const { url, headers, allowInsecureTransport, maxResponseBytes, requestTimeout } = connection;
  requireSecureEndpoint(url, allowInsecureTransport);
  const max = maxResponseBytes ?? DEFAULT_MAX_RESPONSE_SIZE;
  let read: { response: Response; answer: Answer | null };
  try {
    read = await withRequestTimeout(requestTimeout ?? DEFAULT_REQUEST_TIMEOUT, async (signal) => {
      const response = await fetch(url, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', ...headers?.() },
        body: JSON.stringify({ id, variables: withoutUndefined(variables) }),
        // A redirect would carry the headers to wherever it points.
        redirect: 'error',
        signal,
      });
      requireNoRedirect(response);
      // One past the limit is refused whatever its status.
      const text = await readBounded(
        response,
        max,
        () => new RangeError(`The host answered with more than ${max} bytes, the most this client reads.`),
      );
      try {
        return { response, answer: JSON.parse(text) as Answer | null };
      } catch (cause) {
        // A body that is not JSON is the status's to explain.
        if (response.ok) throw cause;
        return { response, answer: null };
      }
    });
  } catch (cause) {
    if (cause instanceof Error && /did not answer within/.test(cause.message))
      throw new TraxOperationError(undefined, cause.message);
    throw cause;
  }
  const { response, answer } = read;
  const error = answer?.errors?.[0];
  if (error) throw new TraxOperationError(error.extensions?.code, error.message);
  // Not 2xx, and no GraphQL error to say why: the request failed, whatever data the body holds.
  if (!response.ok)
    throw new TraxOperationError(
      undefined,
      `The host answered ${[response.status, response.statusText].filter(Boolean).join(' ')}.`,
    );
  // 2xx with no error and no data to read the field from: neither a GraphQL answer nor a value.
  const data: unknown = answer?.data;
  if (typeof data !== 'object' || data === null)
    throw new TraxOperationError(undefined, `The host answered ${response.status} with no GraphQL answer.`);
  let value: unknown = data;
  for (const key of path) value = (value as Record<string, unknown> | null | undefined)?.[key];
  return value as T;
}

function withoutUndefined(values: Record<string, unknown>): Record<string, unknown> {
  return Object.fromEntries(Object.entries(values).filter(([, value]) => value !== undefined));
}
