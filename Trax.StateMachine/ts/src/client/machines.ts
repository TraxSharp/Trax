/**
 * The typed `machines` root, behind the same {@link SnapshotExecutor} seam as the generic mutations.
 *
 * A host serves each machine marked `[TraxMachine]` as its own typed operations:
 * `mutation { machines { <machine> { start discard <event> } } }` and `query { machines { <machine> { get } } }`,
 * each answering with the instance's `id revision state context` or a `problem`. This executor writes those
 * documents for the machines it is told about, so {@link createSnapshotClient}, {@link createDraftSession} and
 * {@link startDraft} drive a typed machine exactly as they drive the generic mutations, and a page moves from one to
 * the other by swapping its executor.
 *
 * Every value is written into the document as a literal, so no document names a generated input type. The answer's
 * typed context is rebuilt into the snapshot the twin reads: the fields the answer holds, with the null ones left
 * out, since a typed context cannot tell a field stored as null from one the state does not hold. The server compares
 * a `clientResult` canonically with a null member equal to an absent one, so a prediction built from it matches.
 *
 * There is no typed save, and no schema hash: a machine served typed moves only through its events, and its version is
 * checked through its persisted documents. Given the machine's `documents` (the host's manifest), the executor sends
 * each operation by its persisted id with its values as variables, never a document: a host that requires persisted
 * operations refuses anything else. A document of another version of the machine is answered `CLIENT_OUTDATED` (the
 * page reloads) or `SERVER_OUTDATED` (retry), and the executor returns either as a problem.
 */
import { eventRefusal } from '../machine';
import { RefusalCode, type ProblemCode } from '../results';
import { isInstant } from '../rules/formats';
import { MAX_STORED_DEPTH } from '../storedText';
import type { MachineSpec, TypedMachine } from '../typed';
import {
  DEFAULT_MAX_RESPONSE_SIZE,
  DEFAULT_REQUEST_TIMEOUT,
  readBounded,
  requireNoRedirect,
  requireSecureEndpoint,
  type HttpExecutorOptions,
  type SnapshotExecutor,
  type SnapshotOutput,
  requireMaxResponseSize,
  requireRequestTimeout,
  withRequestTimeout,
} from './transport';

/**
 * One machine document from the host's exported client manifest (`--trax-export-client`): the persisted document of
 * one operation of one exposed machine.
 */
export interface MachineDocument {
  /** The persisted id the client sends. */
  id: string;
  /** The machine's id (`topic-map`). */
  machine: string;
  /** The operation: `start`, `discard`, `get`, or an event's field name (`chooseFields`). */
  operation: string;
  /** The hash of the machine's IR the document was generated for, which the twin's `irHash` must equal. */
  irHash: string;
  /** The document's text, which declares the variables it takes. */
  document?: string;
  /**
   * The variables the document declares, which a generated client lists instead of the text. Only these are sent;
   * given both, these are read.
   */
  variables?: readonly string[];
}

/** The codes a host answers a machine document of another version with. */
export const OUTDATED_CODES: readonly RefusalCode[] = [RefusalCode.ClientOutdated, RefusalCode.ServerOutdated];

const isOutdated = (code: string | undefined): code is RefusalCode =>
  (OUTDATED_CODES as readonly (string | undefined)[]).includes(code);

/** What the executor needs to know about one exposed machine. */
export interface TypedMachineOperations {
  /** The machine: its id names its field under `machines`, and its version stamps the snapshots rebuilt. */
  machine: TypedMachine<MachineSpec> | { id: string; version: number };
  /**
   * The machine's persisted documents, from the host's client manifest. Every operation is sent by its id with its
   * values as variables; each document selects the whole answer. Each must be of this machine and, for a
   * {@link TypedMachine} that carries its IR hash, of the IR the twin was generated from; otherwise
   * {@link createMachineExecutor} throws. A machine with none throws too: a client never sends a document of its own.
   */
  documents: readonly MachineDocument[];
  /**
   * The event bound to the machine's irreversible effect (`"Pay"`), which `sendSnapshot` fires. Omit for a machine
   * with no effect.
   */
  effectEvent?: string;
}

export interface MachineExecutorOptions extends HttpExecutorOptions {
  /** Every machine the page drives, by any order; a machine not listed is answered `UNKNOWN_MACHINE`. */
  machines: TypedMachineOperations[];
}

/** The machine's field under `machines`: its kebab-case id in camelCase (`topic-map` is `topicMap`). */
export const machineField = (machineId: string): string =>
  machineId
    .split('-')
    .filter((part) => part.length > 0)
    .map((part, i) => (i === 0 ? part : part[0].toUpperCase() + part.slice(1)))
    .join('');

/** The member `key` of `value` when it is an object that has it as its own, or undefined. */
const ownField = (value: unknown, key: string): unknown =>
  typeof value === 'object' && value !== null && Object.prototype.hasOwnProperty.call(value, key)
    ? (value as Record<string, unknown>)[key]
    : undefined;

/** An event's field: the trigger in camelCase (`CancelBuild` is `cancelBuild`), as the server names it. */
export const eventField = (trigger: string): string => {
  // The server's camelCase lowers the leading run of capitals, keeping the last one of a run that a lowercase
  // letter follows (`ID` is `id`, `URLPath` is `urlPath`).
  let upper = 0;
  while (upper < trigger.length && trigger[upper] >= 'A' && trigger[upper] <= 'Z') upper++;
  if (upper === 0) return trigger;
  if (upper === 1 || upper === trigger.length) return trigger.slice(0, upper).toLowerCase() + trigger.slice(upper);
  return trigger.slice(0, upper - 1).toLowerCase() + trigger.slice(upper - 1);
};

interface TypedAnswer {
  id?: string | null;
  revision?: number | null;
  dueAt?: string | null;
  /** False on a replay the instance has moved past: the server cannot know its due time, and `dueAt` means nothing. */
  dueAtKnown?: boolean | null;
  /** On a start: true when this request created the instance, false when it answered an earlier start's. */
  created?: boolean | null;
  state?: string | null;
  context?: Record<string, unknown> | null;
  discarded?: boolean;
  problem?: { code: ProblemCode; message: string } | null;
}

// A context with every null member left out, at every depth. Throws for one nested deeper than a stored snapshot may
// be (MAX_STORED_DEPTH containers, the snapshot that holds the context counting as one): no store wrote it.
export const withoutNulls = (value: unknown): unknown => stripNulls(value, 2);

const stripNulls = (value: unknown, level: number): unknown => {
  if (value === null || typeof value !== 'object') return value;
  if (level > MAX_STORED_DEPTH)
    throw new Error(`The server's answer holds a context nested deeper than ${MAX_STORED_DEPTH} levels.`);
  if (Array.isArray(value)) return value.map((v) => stripNulls(v, level + 1));
  return Object.fromEntries(
    Object.entries(value as Record<string, unknown>)
      .filter(([, v]) => v !== null && v !== undefined)
      .map(([k, v]) => [k, stripNulls(v, level + 1)]),
  );
};

/** Whether a dueAtKnown is one a host writes: true, false, or absent (not known). */
export const isDueAtKnown = (value: unknown): value is boolean | null | undefined =>
  value == null || typeof value === 'boolean';

/**
 * The due time an answer or a push knows: its `dueAt` (an instant, or null for no timer) only when it says
 * `dueAtKnown: true` and carries one; undefined, not known, otherwise.
 */
export const knownDueAt = (value: { dueAt?: string | null; dueAtKnown?: boolean | null }): string | null | undefined =>
  value.dueAtKnown === true && value.dueAt !== undefined ? value.dueAt : undefined;

/** Whether a revision is one a store writes: a whole number from zero that a double holds exactly. */
export const isRevision = (value: unknown): value is number => Number.isSafeInteger(value) && (value as number) >= 0;

/** Whether a due time is one a host writes: null (no timer), absent (not known), or an instant with its offset. */
export const isDueAt = (value: unknown): value is string | null | undefined =>
  value == null || (typeof value === 'string' && isInstant(value));

// Whether `value` is a context: an object, not an array.
export const isContext = (value: unknown): value is Record<string, unknown> =>
  value !== null && typeof value === 'object' && !Array.isArray(value);

const parseInput = (input: unknown): Record<string, unknown> | undefined => {
  if (typeof input !== 'string' || input.length === 0) return undefined;
  const parsed = JSON.parse(input) as unknown;
  return parsed !== null && typeof parsed === 'object' && !Array.isArray(parsed)
    ? (parsed as Record<string, unknown>)
    : undefined;
};

const problem = (code: ProblemCode, message: string): SnapshotOutput => ({
  snapshot: null,
  problem: { code, message },
});

// The variables a document declares (`$id: UUID!` declares `id`): its list, else read from its text, else null when
// neither is known.
const declaredVariables = (document: MachineDocument): Set<string> | null =>
  document.variables !== undefined
    ? new Set(document.variables)
    : document.document === undefined
      ? null
      : new Set([...document.document.matchAll(/\$(\w+)\s*:/g)].map((m) => m[1]));

// Checks a machine's documents against the machine, keyed by operation. A document of another machine, or of another
// IR than the twin's, is refused here rather than sent: the host would answer it client-outdated on every request.
const documentsOf = (typed: TypedMachineOperations): Map<string, MachineDocument> => {
  const machineId = typed.machine.id;
  if (!typed.documents?.length)
    throw new Error(
      `The machine '${machineId}' has no persisted documents. Export the host's client manifest (--trax-export-client) and pass its documents: a client sends only the ids the host registered.`,
    );
  const irHash = 'schemaHash' in typed.machine ? typed.machine.schemaHash : '';
  const byOperation = new Map<string, MachineDocument>();
  for (const document of typed.documents) {
    if (document.machine !== machineId)
      throw new Error(
        `The document '${document.id}' is of the machine '${document.machine}', not '${machineId}'. Pass each machine its own documents.`,
      );
    if (irHash && document.irHash !== irHash)
      throw new Error(
        `The document '${document.id}' was generated for another version of '${machineId}' (IR ${document.irHash}) than its twin (IR ${irHash}). Export the documents again from a host that runs this version.`,
      );
    byOperation.set(document.operation, document);
  }
  return byOperation;
};

// The operations that are not events: an event is never sent by one of their documents.
const OPERATIONS: ReadonlySet<string> = new Set(['start', 'get', 'discard', 'changed']);

type Answered = { answer: TypedAnswer | null | undefined } | { refused: SnapshotOutput };

/**
 * An executor over plain `fetch` for the typed `machines` root. Pass it to {@link createSnapshotClient}; the
 * sessions above it are unchanged. A GraphQL error (an unauthenticated caller, a document the schema refuses) throws,
 * which the session reports as a transport error; a refusal is a problem, as data, and so is `CLIENT_OUTDATED` or
 * `SERVER_OUTDATED`, the host's answer to a persisted document of another version of the machine. An absolute
 * `http:` endpoint on a host that is not loopback throws unless `allowInsecureTransport` is set. A redirect is not
 * followed, and a body larger than `maxResponseSize` (16 MiB by default) is not read: either fails the request, as
 * does one that takes longer than `requestTimeout` (30 seconds by default), which is aborted.
 * @see https://traxsharp.net/docs/sdk-reference/statemachine-api/typescript-package#talking-to-a-server
 */
export function createMachineExecutor(
  endpoint: string,
  options: MachineExecutorOptions,
): SnapshotExecutor {
  requireSecureEndpoint(endpoint, options.allowInsecureTransport);
  const doFetch = options.fetch ?? globalThis.fetch;
  const maxResponseSize = options.maxResponseSize ?? DEFAULT_MAX_RESPONSE_SIZE;
  const requestTimeout = options.requestTimeout ?? DEFAULT_REQUEST_TIMEOUT;
  requireRequestTimeout(requestTimeout);
  requireMaxResponseSize(maxResponseSize);
  const machines = new Map(options.machines.map((m) => [m.machine.id, { ...m, byOperation: documentsOf(m) }]));

  // The answer's status and its body as text, the whole of it under the request timeout.
  const exchange = (body: Record<string, unknown>) =>
    withRequestTimeout(requestTimeout, async (signal) => {
      const response = await doFetch(endpoint, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', ...options.headers?.() },
        body: JSON.stringify(body),
        // A redirect would carry the request, and whatever authenticates it, to another host.
        redirect: 'error',
        signal,
      });
      requireNoRedirect(response);
      return { response, text: await readBounded(response, maxResponseSize) };
    });

  // `field` is the machine's field under `machines` and `name` the operation's under it.
  const post = async (body: Record<string, unknown>, field: string, name: string): Promise<Answered> => {
    type Body = {
      data?: { machines?: Record<string, Record<string, unknown>> } | null;
      errors?: { message: string; extensions?: { code?: string } }[];
    };
    const { response, text } = await exchange(body);
    let answered: Body | null;
    try {
      answered = JSON.parse(text) as Body;
    } catch (error) {
      if (response.ok) throw error;
      answered = null;
    }
    // A GraphQL error with a code is the host's to answer with whatever status it chose; anything else not 2xx failed,
    // whatever its body holds.
    const error = answered?.errors?.[0];
    if (error) {
      const code = error.extensions?.code;
      if (isOutdated(code)) return { refused: problem(code, error.message) };
      throw new Error(error.message);
    }
    if (!response.ok)
      throw new Error(`The server answered ${[response.status, response.statusText].filter(Boolean).join(' ')}.`);
    if (answered === null || typeof answered !== 'object') throw new Error("The server's answer is not JSON.");
    // Read by name, as the C# and Rust clients do: an answer may carry another field before the machine's.
    return { answer: ownField(ownField(answered.data?.machines, field), name) as TypedAnswer | null | undefined };
  };

  return async (operation, input) => {
    const machineId = String(input.machine);
    const typed = machines.get(machineId);
    if (!typed) return problem(RefusalCode.UnknownMachine, `No typed machine named '${machineId}' is configured.`);


    // The answer as the generic mutations give it: the snapshot as JSON, the twin's shape.
    const output = (answer: TypedAnswer | null | undefined): SnapshotOutput | null => {
      if (!answer) return null;
      if (answer.problem) return { snapshot: null, problem: answer.problem, id: answer.id ?? null };
      // An answer with neither a problem nor a snapshot is malformed: a transport failure, not a snapshot this
      // client's machine cannot read, which would stop it as outdated.
      const context = answer.context ?? {};
      if (typeof answer.state !== 'string' || !isContext(context))
        throw new Error("The server's answer holds no state, or a context that is not an object.");
      // A revision the store does not record is null; any other that is not a whole number from zero is no store's.
      if (answer.revision != null && !isRevision(answer.revision))
        throw new Error(
          `The server's answer holds a revision that is not a whole number from zero: ${JSON.stringify(answer.revision)}.`,
        );
      if (!isDueAt(answer.dueAt))
        throw new Error(`The server's answer holds a dueAt that is not an instant: ${JSON.stringify(answer.dueAt)}.`);
      if (!isDueAtKnown(answer.dueAtKnown))
        throw new Error(`The server's answer holds a dueAtKnown that is not a boolean: ${JSON.stringify(answer.dueAtKnown)}.`);
      return {
        snapshot: JSON.stringify({
          machine: machineId,
          version: typed.machine.version,
          state: answer.state,
          context: withoutNulls(context),
        }),
        problem: null,
        id: answer.id ?? null,
        revision: answer.revision ?? null,
        // A due time the server says it cannot know, or does not say it knows, is left out, so it is never read as null
        // ("no timer"): absent is not null.
        ...(knownDueAt(answer) === undefined ? {} : { dueAt: knownDueAt(answer) }),
        // Only a start answers it; left out rather than guessed when the server does not say.
        ...(typeof answer.created === 'boolean' ? { created: answer.created } : {}),
      };
    };

    // One operation, by its persisted id, its values as variables.
    const run = async (name: string, values: Record<string, unknown>): Promise<Answered> => {
      const document = typed.byOperation.get(name);
      if (!document)
        return {
          refused: problem(
            RefusalCode.ClientOutdated,
            `There is no document for '${machineId}.${name}': the documents are of another version of the machine.`,
          ),
        };
      const declared = declaredVariables(document);
      const variables = Object.fromEntries(
        Object.entries(values).filter(([k, v]) => v !== undefined && (declared === null || declared.has(k))),
      );
      return post({ id: document.id, variables }, machineField(machineId), name);
    };

    // A trigger that is not an event the machine declares has no event document to send it by, and is refused here.
    // One whose field is another operation's (`Discard` is `discard`) is refused too, whether or not the machine is
    // known: it would otherwise go out as that operation.
    const notAnEvent = (trigger: string): SnapshotOutput | null => {
      if (OPERATIONS.has(eventField(trigger)))
        return problem(RefusalCode.NoTransition, `'${trigger}' is not an event of '${machineId}'.`);
      const refused = 'core' in typed.machine ? eventRefusal(typed.machine.core.definition, trigger) : null;
      return refused ? problem(refused.code, refused.message) : null;
    };

    const answer = async (answered: Promise<Answered>) => {
      const done = await answered;
      return 'refused' in done ? done.refused : output(done.answer);
    };

    switch (operation) {
      case 'startSnapshot':
        return answer(run('start', { input: parseInput(input.input), requestId: input.requestId }));

      case 'advanceSnapshot': {
        const trigger = String(input.trigger);
        return (
          notAnEvent(trigger) ??
          answer(
            run(eventField(trigger), {
              id: input.id,
              input: parseInput(input.input),
              requestId: input.requestId,
              clientResult: input.clientResult ?? undefined,
            }),
          )
        );
      }

      case 'sendSnapshot':
        if (!typed.effectEvent) return problem(RefusalCode.NoEffect, `Machine '${machineId}' has no effect to send.`);
        return (
          notAnEvent(typed.effectEvent) ??
          answer(
            run(eventField(typed.effectEvent), {
              id: input.id,
              requestId: input.requestId ?? `send:${String(input.id)}`,
            }),
          )
        );

      case 'loadSnapshot': {
        const done = await run('get', { id: input.id });
        if ('refused' in done) return done.refused;
        return done.answer ? output(done.answer) : problem(RefusalCode.NotFound, 'No draft with that id.');
      }

      case 'discardSnapshot': {
        const done = await run('discard', { id: input.id, requestId: input.requestId });
        if ('refused' in done) return done.refused;
        const discarded = done.answer;
        return discarded
          ? { snapshot: null, problem: discarded.problem ?? null, discarded: discarded.discarded ?? false }
          : null;
      }

      case 'saveSnapshot':
        return problem(
          RefusalCode.SaveNotAllowed,
          `Machine '${machineId}' is served typed: it moves only through its declared events.`,
        );
    }
  };
}
