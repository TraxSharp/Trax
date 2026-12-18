// Reading and following a run the caller started (the host's runProgress query and subscription), over a generated
// client's connection. The types come from the generated client, which writes them from the documents' selections.

import type { TraxClient } from './traxClient';

/** A step of a run, as far as following one reads it: its position and its kind key it. */
export interface RunStepLike {
  position: number;
  kind: string;
}

/** A run as the runProgress query answers it, as far as following one reads it. */
export interface RunProgressLike {
  state: unknown;
  steps: readonly RunStepLike[];
  failure: string | null;
  problem: unknown;
  retriedAs?: string | null;
}

/** A change to a run as the runProgress subscription sends it, as far as following one reads it. */
export interface RunProgressEventLike {
  sequence: number;
  state?: unknown;
  step?: RunStepLike | null;
  failure?: string | null;
  problem?: unknown;
  retriedAs?: string | null;
}

/** Reading and following runs over one client: what a generated `progress.g.ts` exports. */
export interface RunProgressReader<Run extends RunProgressLike, Event extends RunProgressEventLike> {
  /** Your run, read once: where it stands and the steps it took. Any run you did not start answers NOT_FOUND. */
  readRunProgress(runId: string): Promise<Run>;
  /**
   * Follows your run: `onEvent` gets each change of state and each step as it happens, then `onEnd()` once the stream
   * ends, after the run does, or `onEnd(error)` when the host refused it. When configureTrax is called while following,
   * it closes the socket the stream is on and the run has not ended: `onEnd` gets a TraxOperationError with the code
   * `CONNECTION_CHANGED`, so call this again to follow the run over the new connection. A `sequence` that skips a
   * number means events were lost: read the run again. Returns the function that stops following.
   */
  followRunProgress(runId: string, onEvent: (event: Event) => void, onEnd?: (error?: unknown) => void): () => void;
}

/** Reads and follows runs over `client`, by the persisted ids of the runProgress query and subscription. */
export function createRunProgress<Run extends RunProgressLike, Event extends RunProgressEventLike>(
  client: TraxClient,
  queryId: string,
  streamId: string,
): RunProgressReader<Run, Event> {
  return {
    readRunProgress: (runId) => client.sendDocument<Run>(queryId, { runId }, ['runProgress']),
    followRunProgress: (runId, onEvent, onEnd) =>
      client.followDocument<Event>(streamId, { runId }, 'runProgress', onEvent, onEnd, 'following this run: follow it again'),
  };
}
