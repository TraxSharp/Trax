import type { SnapshotMachine } from "./machine";
import type { Snapshot } from "./types";

/**
 * The exhaustive cross-runtime differential corpus. TypeScript is the oracle: it drives the engine over
 * every reachable snapshot x trigger x sample-input and records the outcome as canonical wire (on a
 * transition) or a rejection code (PD7: code only, never detail). The corpus is committed; every runtime
 * replays it and must reproduce each outcome, which proves the hand-written twin reducers stay identical
 * (PD1). C# replays the same file (see DifferentialConformanceTests).
 *
 * Coverage:
 *   1. BFS from the initial snapshot over the machine's own transitions — reaches every state whose
 *      context a trigger can populate.
 *   2. Declared `seeds` (the IR's `differential.seeds`) — representative valid contexts for states a
 *      trigger cannot reach (e.g. checkout's Review/Paid, whose items/total arrive via autosave). A state may
 *      have several seeds, and each is a start point the search expands like the initial snapshot.
 * At every reachable snapshot we fire every trigger x sample-input; the bulk of the corpus is rejections.
 *
 * The file is corpus format 2 (conformance/PROTOCOL.md): each given snapshot once in a `givens` table, one line per
 * case referencing it, and a (state, trigger) pair the IR has no edge for written once in `noTransition` instead of
 * once per given and input. Every replayer refuses a corpus of any other format.
 */
export interface DifferentialSpec {
  id: string;
  version: number;
  states: string[];
  triggers: string[];
  /**
   * The IR's edges. Read only to tell which (state, trigger) pairs have none, which the corpus writes once; a spec
   * without them writes every case out.
   */
  transitions?: ReadonlyArray<{ from: string; trigger: string }>;
  /** The IR's outcome triggers (`Fetching.done`) and their state and edges; their samples are train outputs. */
  outcomes?: Record<string, unknown>;
  /** The IR's timers (`Review.after`), fired through `applyTimer` with no input. */
  timers?: ReadonlyArray<{ trigger: string; state?: string }>;
  differential?: {
    samples?: Record<string, unknown[]>;
    /** A state's seed context, or a list of them when the state is seeded more than once. */
    seeds?: Record<string, Record<string, unknown> | Record<string, unknown>[]>;
    /**
     * A dense validator/guard probe: each context is crossed with EVERY state, producing given snapshots
     * that may be unreachable on purpose (a machine never lands in state X with context C, but a client or
     * a bug might send it). This is what complex machines need beyond BFS + seeds — it is where the
     * invalid-context and guard-failed divergences hide. Keep the set small and shape-valid.
     */
    contexts?: Record<string, unknown>[];
  };
}

// Every seed context of a state: the IR writes a single seed as the context itself, several as a list.
function seedContexts(
  seeds: Record<string, unknown> | Record<string, unknown>[],
): Record<string, unknown>[] {
  return Array.isArray(seeds) ? seeds : [seeds];
}

/** One case as every replayer runs it: the snapshot it starts from, what it fires, and what the oracle answered. */
export type DifferentialCase = {
  given: Snapshot;
  when: { trigger: string; input?: unknown };
  expect:
    | { outcome: "transitioned"; wire: string }
    | { outcome: "rejected"; reason: string };
};

/** A given snapshot in the corpus's `givens` table: the machine and version are the corpus's own. */
export interface CorpusGiven {
  state: string;
  context: Record<string, unknown>;
}

/** One line of the corpus: the given it starts from, by key, the trigger and input, and `wire` or `reason`. */
export interface CorpusCase {
  given: string;
  trigger: string;
  input?: unknown;
  wire?: string;
  reason?: string;
}

/** The corpus format this engine writes and the only one any replayer reads. */
export const CORPUS_FORMAT = 2;

/** A differential corpus, format 2: what `differential.json` holds. */
export interface DifferentialCorpus {
  format: typeof CORPUS_FORMAT;
  machine: string;
  version: number;
  generated: string;
  /** Every given snapshot once, keyed by a hash of its wire, in IR state order and then by wire. */
  givens: Record<string, CorpusGiven>;
  /**
   * The triggers each state has no edge for in the IR, in IR order. Fired with no input from every given in that
   * state, each answers `NO_TRANSITION`.
   */
  noTransition: Record<string, string[]>;
  /** Every other case, ordered by given, then trigger (IR order), then sample. */
  cases: CorpusCase[];
}

const GENERATED =
  "GENERATED differential corpus. Do not hand-edit; regenerate with UPDATE_DIFFERENTIAL=1. " +
  "TypeScript is the oracle; every runtime replays and must reproduce each outcome.";

const NO_TRANSITION = "NO_TRANSITION";

// FNV-1a, 64 bits, over the UTF-8 bytes; 12 hex digits name a given. Not a security boundary: the generator
// refuses a collision, and a replayer only looks a key up.
function givenKey(wire: string): string {
  let hash = 0xcbf29ce484222325n;
  for (const byte of new TextEncoder().encode(wire)) {
    hash ^= BigInt(byte);
    hash = (hash * 0x100000001b3n) & 0xffffffffffffffffn;
  }
  return hash.toString(16).padStart(16, "0").slice(0, 12);
}

// Whether the IR has an edge for `trigger` out of `state`: a transition, an outcome of the state's invoked train
// with an edge, or the state's timer. Null when the spec does not carry its transitions, so nothing is folded.
function edgeOracle(spec: DifferentialSpec): ((state: string, trigger: string) => boolean) | null {
  if (!spec.transitions) return null;
  const transitions = spec.transitions;
  return (state, trigger) => {
    const outcome = spec.outcomes?.[trigger] as { state?: string; edges?: unknown[] } | undefined;
    if (outcome !== undefined) return outcome.state === state && (outcome.edges?.length ?? 0) > 0;
    const timer = (spec.timers ?? []).find((t) => t.trigger === trigger);
    if (timer !== undefined) return timer.state === state;
    return transitions.some((t) => t.from === state && t.trigger === trigger);
  };
}

export function enumerate<S extends string, T extends string>(
  machine: SnapshotMachine<S, T>,
  spec: DifferentialSpec,
): DifferentialCorpus {
  // Outcome triggers are enumerated after the user's own triggers, and each is applied through the entry point
  // that owns it, `applyOutcome`, as the C# replay applies it through its outcome path; `advance` refuses them.
  // The corpus covers only the pure half (the twin holds no token, so it cannot tell a stale outcome from a live
  // one).
  //
  // Timer triggers come last, each through `applyTimer`, as the C# replay applies them through `AdvanceTimer`. A timer
  // carries no input, and the corpus records only the declared timer and its transition: never a due time or a
  // revision, which the server keeps beside the snapshot.
  const outcomes = Object.keys(spec.outcomes ?? {}).sort();
  const outcomeSet = new Set(outcomes);
  const timers = (spec.timers ?? []).map((t) => t.trigger).sort();
  const timerSet = new Set(timers);
  const triggers = [...spec.triggers, ...outcomes, ...timers];
  const fire = (snap: Snapshot, trigger: string, input: unknown) =>
    outcomeSet.has(trigger)
      ? machine.applyOutcome(snap, trigger, input)
      : timerSet.has(trigger)
        ? machine.applyTimer(snap, trigger)
        : machine.advance(snap, trigger, input);
  const samples = spec.differential?.samples ?? {};
  const seeds = spec.differential?.seeds ?? {};
  const contexts = spec.differential?.contexts ?? [];

  // Every trigger is fired with no payload plus each declared sample input.
  const inputsFor = (trigger: string): unknown[] =>
    timerSet.has(trigger) ? [undefined] : [undefined, ...(samples[trigger] ?? [])];

  // Phase 1 — discover every reachable snapshot by driving the machine's own transitions from the
  // initial snapshot and each declared seed.
  const reachable = new Map<string, Snapshot>();
  const queue: Snapshot[] = [machine.createInitialSnapshot()];
  for (const [state, contexts] of Object.entries(seeds)) {
    for (const context of seedContexts(contexts)) {
      queue.push({ machine: spec.id, version: spec.version, state, context });
    }
  }
  while (queue.length > 0) {
    const snap = queue.shift() as Snapshot;
    const wire = machine.serialize(snap);
    if (reachable.has(wire)) continue;
    reachable.set(wire, snap);
    for (const trigger of triggers) {
      for (const input of inputsFor(trigger)) {
        const r = fire(snap, trigger, input);
        if (r.outcome === "transitioned") queue.push(r.snapshot);
      }
    }
  }

  // Dense probe — cross each declared context with EVERY state. These given snapshots may be unreachable
  // on purpose; they exercise guards and target validators that BFS never lands on (this is where the
  // invalid-context and guard-failed divergences a complex machine can hide are caught).
  for (const context of contexts) {
    for (const state of spec.states) {
      const snap = {
        machine: spec.id,
        version: spec.version,
        state,
        context,
      } as Snapshot;
      reachable.set(machine.serialize(snap), snap);
    }
  }

  // Phase 2 — at every given snapshot fire every trigger x input. Givens go in the IR's state order, then by wire, so
  // renaming a state or a trigger edits its lines where they are instead of moving them.
  const stateIndex = new Map(spec.states.map((s, i) => [s, i] as const));
  const rank = (state: string) => stateIndex.get(state) ?? spec.states.length;
  const wires = [...reachable.keys()].sort((a, b) => {
    const byState =
      rank((reachable.get(a) as Snapshot).state) - rank((reachable.get(b) as Snapshot).state);
    return byState !== 0 ? byState : a < b ? -1 : a > b ? 1 : 0;
  });

  const givens: Record<string, CorpusGiven> = {};
  const fired: { key: string; state: string; trigger: string; input: unknown; r: ReturnType<typeof fire> }[] = [];
  for (const wire of wires) {
    const key = givenKey(wire);
    if (Object.prototype.hasOwnProperty.call(givens, key))
      throw new Error(`Two given snapshots of '${spec.id}' share the key ${key}; the corpus cannot name them apart.`);
    const given = JSON.parse(wire) as Snapshot;
    givens[key] = { state: given.state, context: given.context };
    const snap = reachable.get(wire) as Snapshot;
    for (const trigger of triggers)
      for (const input of inputsFor(trigger))
        fired.push({ key, state: given.state, trigger, input, r: fire(snap, trigger, input) });
  }

  // A pair the IR has no edge for answers NO_TRANSITION whatever the context and input, so it is written once. Where
  // an edge exists the answer can depend on the context (an outcome no OnDone edge accepts), so every case stays.
  const hasEdge = edgeOracle(spec);
  const folded = new Set<string>();
  if (hasEdge) {
    const pair = (state: string, trigger: string) => JSON.stringify([state, trigger]);
    const candidates = new Set<string>();
    const kept = new Set<string>();
    for (const f of fired) {
      const p = pair(f.state, f.trigger);
      if (hasEdge(f.state, f.trigger)) continue;
      if (f.r.outcome === "rejected" && f.r.reason === NO_TRANSITION) candidates.add(p);
      else kept.add(p);
    }
    for (const p of candidates) if (!kept.has(p)) folded.add(p);
  }

  const noTransition: Record<string, string[]> = {};
  for (const state of spec.states) {
    const list = triggers.filter((t) => folded.has(JSON.stringify([state, t])));
    if (list.length > 0) noTransition[state] = list;
  }

  const cases: CorpusCase[] = [];
  for (const f of fired) {
    if (folded.has(JSON.stringify([f.state, f.trigger]))) continue;
    const c: CorpusCase = { given: f.key, trigger: f.trigger };
    if (f.input !== undefined) c.input = f.input;
    if (f.r.outcome === "transitioned") c.wire = machine.serialize(f.r.snapshot);
    else c.reason = f.r.reason;
    cases.push(c);
  }

  return {
    format: CORPUS_FORMAT,
    machine: spec.id,
    version: spec.version,
    generated: GENERATED,
    givens,
    noTransition,
    cases,
  };
}

/**
 * The golden as committed: the header pretty-printed, then one line per given, per folded state and per case, so a
 * change to one case edits one line. Ends with a newline.
 */
export function serializeCorpus(corpus: DifferentialCorpus): string {
  const block = (open: string, close: string, lines: string[]) =>
    lines.length === 0 ? `${open}${close}` : `${open}\n${lines.map((l) => `    ${l}`).join(",\n")}\n  ${close}`;
  const givens = Object.entries(corpus.givens).map(
    ([key, g]) => `${JSON.stringify(key)}: ${JSON.stringify({ state: g.state, context: g.context })}`,
  );
  const folded = Object.entries(corpus.noTransition).map(
    ([state, triggers]) => `${JSON.stringify(state)}: ${JSON.stringify(triggers)}`,
  );
  const cases = corpus.cases.map((c) => JSON.stringify(c));
  return (
    "{\n" +
    `  "format": ${JSON.stringify(corpus.format)},\n` +
    `  "machine": ${JSON.stringify(corpus.machine)},\n` +
    `  "version": ${JSON.stringify(corpus.version)},\n` +
    `  "generated": ${JSON.stringify(corpus.generated)},\n` +
    `  "givens": ${block("{", "}", givens)},\n` +
    `  "noTransition": ${block("{", "}", folded)},\n` +
    `  "cases": ${block("[", "]", cases)}\n` +
    "}\n"
  );
}

const isObject = (v: unknown): v is Record<string, unknown> =>
  typeof v === "object" && v !== null && !Array.isArray(v);

/**
 * Reads a committed corpus. Throws on a corpus of any format but {@link CORPUS_FORMAT}, and on one whose case names a
 * given it does not hold or carries both or neither of `wire` and `reason`.
 */
export function readCorpus(text: string): DifferentialCorpus {
  const doc = JSON.parse(text) as unknown;
  if (!isObject(doc) || doc.format !== CORPUS_FORMAT)
    throw new Error(
      `The differential corpus is format ${isObject(doc) ? JSON.stringify(doc.format ?? null) : "unknown"}; ` +
        `this engine reads format ${CORPUS_FORMAT} only. Regenerate it.`,
    );
  const corpus = doc as unknown as DifferentialCorpus;
  if (!isObject(corpus.givens) || !isObject(corpus.noTransition) || !Array.isArray(corpus.cases))
    throw new Error("The differential corpus has no givens, noTransition or cases.");
  for (const triggers of Object.values(corpus.noTransition))
    if (!Array.isArray(triggers) || triggers.some((t) => typeof t !== "string"))
      throw new Error("The differential corpus's noTransition lists something other than triggers.");
  for (const c of corpus.cases)
    if (typeof c.trigger !== "string" || !Object.prototype.hasOwnProperty.call(corpus.givens, c.given) || (c.wire === undefined) === (c.reason === undefined))
      throw new Error(`The differential corpus has a case it cannot replay: ${JSON.stringify(c)}.`);
  return corpus;
}

/**
 * Every case the corpus holds, as a replayer runs it: its cases, then each folded pair once per given in its state,
 * with no input, expecting `NO_TRANSITION`.
 */
export function expandCorpus(corpus: DifferentialCorpus): DifferentialCase[] {
  const snapshot = (key: string): Snapshot => {
    const g = corpus.givens[key] as CorpusGiven;
    return { machine: corpus.machine, version: corpus.version, state: g.state, context: g.context };
  };
  const out: DifferentialCase[] = corpus.cases.map((c) => ({
    given: snapshot(c.given),
    when: c.input === undefined ? { trigger: c.trigger } : { trigger: c.trigger, input: c.input },
    expect:
      c.wire !== undefined
        ? { outcome: "transitioned", wire: c.wire }
        : { outcome: "rejected", reason: c.reason as string },
  }));
  for (const [key, g] of Object.entries(corpus.givens))
    for (const trigger of Object.prototype.hasOwnProperty.call(corpus.noTransition, g.state) ? corpus.noTransition[g.state] : [])
      out.push({ given: snapshot(key), when: { trigger }, expect: { outcome: "rejected", reason: NO_TRANSITION } });
  return out;
}
