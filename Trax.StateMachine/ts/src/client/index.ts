/**
 * `@traxsharp/state-machine/client` — talking to a Trax server about a stored draft.
 *
 * The core package is pure: a reducer, a rule interpreter, and codegen, with no I/O anywhere. This
 * subpath is the one place that knows a server exists. It is a separate entry point so importing the
 * engine never drags a transport (or the `fetch` global) into a bundle that only wanted the reducer.
 *
 *   transport.ts    the shapes an executor answers, and the client the sessions use inside
 *   machines.ts     an executor over the typed `machines` root, for a machine the host exposes, which sends
 *                   only the persisted documents the host registered
 *   draftSession.ts one machine + one draft id, bound; every method total (never throws); and
 *                   startDraft, which creates a draft under an id the server mints
 *   machineServer.ts createMachineServer: the typed operations and the push stream of one exposed
 *                   machine, as the MachineServer a ServerMachineController (or useServerMachine, at
 *                   `@traxsharp/state-machine/react`) drives an instance through: the server owns it, the twin predicts
 *   traxClient.ts   createTraxClient: the connection, socket and persisted-document transport a generated client
 *                   (`trax client`) binds to, so its files carry only ids, types and re-exports
 *   runProgress.ts  createRunProgress: reading and following a run over such a client
 *
 * Typical wiring:
 *
 *   const executor = createMachineExecutor('/graphql', { machines: [{ machine: checkout, documents }] });
 *   const started  = await startDraft({ executor, machine: checkout, requestId: crypto.randomUUID() });
 *   if (started.ok) {
 *     const session = createDraftSession({ executor, machine: checkout, id: started.id });
 *     await session.advance('Next', { requestId: crypto.randomUUID() });
 *   }
 */
export {
  type AdvanceOptions,
  type HttpExecutorOptions,
  type StartOptions,
  type SnapshotClient,
  type SnapshotExecutor,
  type SnapshotOperation,
  type SnapshotOutput,
  type SnapshotProblem,
  requireSecureEndpoint,
  DEFAULT_REQUEST_TIMEOUT,
} from './transport';

export {
  createMachineExecutor,
  type MachineDocument,
  type MachineExecutorOptions,
  type TypedMachineOperations,
} from './machines';

export {
  createDraftSession,
  startDraft,
  TRANSPORT_ERROR,
  type DraftMessages,
  type DraftResult,
  type DraftSession,
  type DraftSessionOptions,
  type StartDraftOptions,
  type StartResult,
} from './draftSession';

export {
  createMachineServer,
  persistedMessageReplacer,
  retryClosedSocket,
  DEFAULT_RESUBSCRIBE_DELAYS,
  DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS,
  type DiscardResponse,
  type MachineServerOptions,
  type PersistedSubscriptionSocket,
  type SubscriptionSink,
  type TypedMachineServer,
} from './machineServer';

export {
  ServerMachineController,
  DEFAULT_RETRY_DELAYS,
  TRANSPORT_FAILED,
  type EventResponse,
  type GetResponse,
  type MachineServer,
  type SendOutcome,
  type ServerMachineError,
  type ServerMachineOptions,
  type ServerMachineView,
  type ServerProblem,
  type ServerSnapshot,
  type StartResponse,
  type StreamEndReason,
  type StreamMessage,
  type SyncOptions,
  type SyncOutcome,
} from '../server/serverController';

export {
  createTraxClient,
  requireSecureSocket,
  TraxOperationError,
  type MachineDocuments,
  type ResolvedTraxConnection,
  type TraxClient,
  type TraxConnection,
  type TraxSocket,
  type TraxSocketFactory,
  type TraxSocketOptions,
} from './traxClient';

export {
  createRunProgress,
  type RunProgressEventLike,
  type RunProgressLike,
  type RunProgressReader,
  type RunStepLike,
} from './runProgress';
