import { durationTicks } from "./duration";
import { MAX_NESTING, nestsTooDeep } from "./nesting";
import {
  RefusalCode,
  type AdvanceResult,
  type RehydrationResult,
} from "./results";
import type {
  ContextValidator,
  Facts,
  MachineDefinition,
  MachineTimer,
  Snapshot,
  TransitionDefinition,
} from "./types";
import { ownMember, type RuleOptions } from "./rules/interpreter";
import { instantTicks } from "./rules/formats";
import { storedTextProblems, unstorable } from "./storedText";
import { searchPlan, type PlanRequest, type PlanResult } from "./plan";

/**
 * Interprets a {@link MachineDefinition} over {@link Snapshot}s — the TypeScript half of the
 * cross-language contract. The C# {@link SnapshotMachine} (Trax.StateMachine) is the other
 * half, and the shared conformance fixtures prove they behave identically.
 *
 * A plain reducer: `advance` matches the edges out of the snapshot's state, picks the FIRST whose
 * guard passes, and takes that edge's `to` as the destination — so the destination and the reducer
 * come from the SAME chosen edge and cannot disagree. Every public operation is total (never throws).
 *
 * One engine contract with the server: `advance` takes only the triggers a caller sends, an invoked train's
 * outcome goes through `applyOutcome`, and a state's timer through `applyTimer`. Refusals, first match wins: an
 * input or a context that nests deeper than 512 arrays and objects (`INVALID_INPUT`, `INVALID_CONTEXT`); an unknown
 * state (`NO_TRANSITION`); an outcome trigger (`OUTCOME_BOUND`); a timer trigger (`TIMER_BOUND`); no edge
 * from the state (`NO_TRANSITION`); an input that does not match the trigger's declared schema (`INVALID_INPUT`);
 * a guard that declines (`GUARD_FAILED`); a target whose timer reads a duration the successor context does not hold
 * within bounds (`INVALID_INPUT`); a successor context the target refuses (`INVALID_CONTEXT`).
 * @see https://traxsharp.net/docs/sdk-reference/statemachine-api/typescript-package#the-engine-and-the-typed-view
 */
export class SnapshotMachine<S extends string, T extends string> {
  private readonly stateSet: ReadonlySet<string>;
  private readonly outcomeTriggers: ReadonlySet<string>;
  private readonly timerTriggers: ReadonlySet<string>;

  constructor(private readonly def: MachineDefinition<S, T>) {
    this.stateSet = new Set<string>(def.states);
    this.outcomeTriggers = new Set<string>(def.outcomeTriggers ?? []);
    this.timerTriggers = new Set<string>(
      Object.values<MachineTimer | undefined>(def.timers ?? {}).flatMap((t) =>
        t ? [t.trigger] : [],
      ),
    );
  }

  get definition(): MachineDefinition<S, T> {
    return this.def;
  }

  createInitialSnapshot(): Snapshot {
    return {
      machine: this.def.id,
      version: this.def.version,
      state: this.def.initialState,
      context: this.def.createInitialContext(),
    };
  }

  advance(snapshot: Snapshot, trigger: string, input?: unknown, facts?: Facts): AdvanceResult {
    const deep = tooDeep(snapshot, input);
    if (deep) return deep;
    // Unknown state/trigger tokens can fire nothing, so they degrade to a handled rejection.
    if (!this.stateSet.has(snapshot.state))
      return rejected(
        RefusalCode.NoTransition,
        `Unknown state '${snapshot.state}'.`,
      );
    // An outcome records what an invoked run produced; from a caller, its input would be whatever was sent.
    if (this.outcomeTriggers.has(trigger))
      return rejected(RefusalCode.OutcomeBound, OUTCOME_BOUND_DETAIL);
    // A timer is the server acting once a state has been held long enough; no caller fires it.
    if (this.timerTriggers.has(trigger))
      return rejected(RefusalCode.TimerBound, TIMER_BOUND_DETAIL);

    const matches = this.def.transitions.filter(
      (t) => t.from === snapshot.state && t.trigger === trigger,
    );
    if (matches.length === 0)
      return rejected(
        RefusalCode.NoTransition,
        `No transition from '${snapshot.state}' on '${trigger}'.`,
      );

    // The input is checked against the trigger's declared schema before any guard reads it.
    const inputError = this.inputProblem(trigger, input);
    if (inputError != null)
      return rejected(RefusalCode.InvalidInput, inputError);

    try {
      // A guard is hand-written per runtime and may throw on unexpected input, so evaluate it inside the
      // totality backstop: a throwing guard degrades to internal-error rather than escaping advance (PD4).
      // The first edge whose conditions all hold is taken; each condition is evaluated once, so a refusal says the
      // first refused edge's message without asking a guard again.
      let message: string | undefined;
      for (const t of matches) {
        const failed = failure(t, snapshot.context, input, optionsOf(facts));
        if (failed === null) return this.take(snapshot, t, input);
        message ??= failed.message;
      }
      return rejected(
        RefusalCode.GuardFailed,
        message ??
          `A transition from '${snapshot.state}' on '${trigger}' exists but its guard rejected the input.`,
      );
    } catch (e) {
      // Totality backstop: the engine must never surface an exception to a caller.
      return rejected(RefusalCode.InternalError, errorMessage(e));
    }
  }

  /**
   * Applies an invoked train's outcome (`Fetching.done`, `.failed`, `.cancelled`) with the train's output as
   * its input, the way the server applies a run's outcome. The separate entry point for outcomes: `advance` is
   * for the triggers a caller sends, and refuses these. A success tries the state's `OnDone` edges in
   * declaration order and takes the first whose guard accepts the output; an output no edge accepts, and an
   * outcome of a state the snapshot is not in, are `NO_TRANSITION`. An output that does not match the train's
   * output schema is `INVALID_INPUT`. Never throws.
   */
  applyOutcome(
    snapshot: Snapshot,
    trigger: string,
    output?: unknown,
    facts?: Facts,
  ): AdvanceResult {
    const deep = tooDeep(snapshot, output);
    if (deep) return deep;
    if (!this.stateSet.has(snapshot.state))
      return rejected(
        RefusalCode.NoTransition,
        `Unknown state '${snapshot.state}'.`,
      );
    if (!this.outcomeTriggers.has(trigger))
      return rejected(
        RefusalCode.NoTransition,
        `'${trigger}' is not an outcome of this machine.`,
      );

    const matches = this.def.transitions.filter(
      (t) => t.from === snapshot.state && t.trigger === trigger,
    );
    if (matches.length === 0)
      return rejected(
        RefusalCode.NoTransition,
        `No transition from '${snapshot.state}' on '${trigger}'.`,
      );

    const outputError = this.inputProblem(trigger, output);
    if (outputError != null)
      return rejected(RefusalCode.InvalidInput, outputError);

    try {
      const chosen = matches.find((t) =>
        guardPasses(t, snapshot.context, output, optionsOf(facts)),
      );
      // An output no OnDone edge accepts has nowhere to go; it is not a guard a caller could satisfy by sending
      // something else, so it is a no-transition, as on the server.
      if (!chosen)
        return rejected(
          RefusalCode.NoTransition,
          `No OnDone edge from '${snapshot.state}' accepts the train's output.`,
        );
      return this.take(snapshot, chosen, output);
    } catch (e) {
      return rejected(RefusalCode.InternalError, errorMessage(e));
    }
  }

  // The chosen edge is the single source of BOTH the destination and the reducer.
  private take(
    snapshot: Snapshot,
    chosen: TransitionDefinition<S, T>,
    input: unknown,
  ): AdvanceResult {
    const newContext = chosen.reduce
      ? chosen.reduce(snapshot.context, input)
      : clone(snapshot.context);
    return this.enter(chosen.to, newContext);
  }

  // The successor of a transition into toState: the target's timer reads its duration from the context first, so a
  // duration the context does not hold within bounds is refused as input before the context is validated, as on the
  // server; then the target's validator.
  private enter(
    toState: string,
    newContext: Record<string, unknown>,
  ): AdvanceResult {
    // A custom reduction's context is checked before anything recurses over it, as the Rust engine checks it.
    if (nestsTooDeep(newContext))
      return rejected(RefusalCode.InvalidContext, "The context nests deeper than 512 arrays and objects.");

    const timerError = this.timerProblem(toState, newContext);
    if (timerError != null)
      return rejected(RefusalCode.InvalidInput, timerError);

    const contextError = this.validateContext(toState, newContext);
    if (contextError != null)
      return rejected(RefusalCode.InvalidContext, contextError);

    return {
      outcome: "transitioned",
      snapshot: {
        machine: this.def.id,
        version: this.def.version,
        state: toState,
        context: newContext,
      },
    };
  }

  // Why entering `state` with `context` cannot arm its timer: the duration field is missing, not an ISO-8601
  // duration, or outside the declared bounds. Null when the state has no timer, a fixed one, or a duration in bounds.
  private timerProblem(
    state: string,
    context: Record<string, unknown>,
  ): string | null {
    const field = ownMember(this.def.timers, state)?.field;
    if (!field) return null;
    const ticks = durationTicks(context[field.name]);
    if (ticks == null)
      return `The timer of ${state} reads '${field.name}', which must hold an ISO-8601 duration such as "PT5M".`;
    const min = durationTicks(field.min);
    const max = durationTicks(field.max);
    if (min == null || max == null || ticks < min || ticks > max)
      return `The timer of ${state} waits ${String(context[field.name])}, outside its bounds of ${field.min} to ${field.max}.`;
    return null;
  }

  // Why the input does not match the trigger's declared schema, or null. A validator that throws refuses.
  private inputProblem(trigger: string, input: unknown): string | null {
    const validate = ownMember(this.def.inputValidators, trigger);
    if (!validate) return null;
    try {
      return validate(input);
    } catch {
      return "The input could not be read.";
    }
  }

  /**
   * Fires the timer `trigger` (`<State>.after`) of the state the snapshot is in, the way the server applies a due
   * timer: the context is carried to the timer's target unchanged. The separate entry point for timers: `advance`
   * refuses them. A trigger that is not the timer of the snapshot's state is `NO_TRANSITION`; a target whose own
   * timer reads a duration the context does not hold within bounds is `INVALID_INPUT`; a target that refuses the
   * context is `INVALID_CONTEXT`. The twin never fires a timer on its own: it holds no entry time. Never throws.
   */
  applyTimer(snapshot: Snapshot, trigger: string): AdvanceResult {
    const deep = tooDeep(snapshot, undefined);
    if (deep) return deep;
    if (!this.stateSet.has(snapshot.state))
      return rejected(
        RefusalCode.NoTransition,
        `Unknown state '${snapshot.state}'.`,
      );
    const timer = ownMember(this.def.timers, snapshot.state);
    if (!timer || timer.trigger !== trigger)
      return rejected(
        RefusalCode.NoTransition,
        `No timer fires from '${snapshot.state}' on '${trigger}'.`,
      );
    try {
      return this.enter(timer.target, clone(snapshot.context));
    } catch (e) {
      return rejected(RefusalCode.InternalError, errorMessage(e));
    }
  }

  /**
   * The timer declared on the snapshot's state, or null when the state has none: its trigger, its target and its
   * declared duration (fixed `after`, or the context `field` with its bounds). Reports no due time: the twin holds
   * no entry time, so the server sends that beside the snapshot.
   */
  timer(snapshot: Snapshot): MachineTimer | null {
    const timer = ownMember(this.def.timers, snapshot.state);
    if (!timer) return null;
    return {
      trigger: timer.trigger,
      target: timer.target,
      ...(timer.after !== undefined ? { after: timer.after } : {}),
      ...(timer.field !== undefined ? { field: { ...timer.field } } : {}),
    };
  }

  /**
   * Reads a stored snapshot. Pass `{ fromServer: true }` only for a snapshot the server sent: its context is then
   * trusted on a custom rule this twin has no handler for (the server already evaluated it), and still checked for
   * its shape and every built-in rule. A snapshot from anywhere else is checked in full.
   */
  rehydrate(
    json: string,
    options?: { fromServer?: boolean },
  ): RehydrationResult {
    // Totality backstop: any parse/validation path that throws degrades to a typed Error here.
    try {
      return this.rehydrateCore(json, options?.fromServer === true);
    } catch (e) {
      return error(RefusalCode.Malformed, errorMessage(e));
    }
  }

  private rehydrateCore(
    json: string,
    fromServer: boolean,
  ): RehydrationResult {
    let node: unknown;
    try {
      node = JSON.parse(json);
    } catch {
      return error(RefusalCode.Malformed, "Input is not valid JSON.");
    }

    // What the C# reader refuses although JSON.parse reads it (./storedText.ts): too deep, a key twice, a lone
    // surrogate in what it reads first.
    const unreadable = storedTextProblems(json);
    if (
      unreadable.root ||
      unreadable.members.has("machine") ||
      unreadable.members.has("state")
    )
      return error(RefusalCode.Malformed, "The snapshot could not be read.");

    if (typeof node !== "object" || node === null || Array.isArray(node))
      return error(
        RefusalCode.Malformed,
        "Snapshot must be a JSON object.",
      );

    const obj = node as Record<string, unknown>;
    const machine = typeof obj.machine === "string" ? obj.machine : null;
    const stateToken = typeof obj.state === "string" ? obj.state : null;
    const version = asInt(obj.version);
    const context = isPlainObject(obj.context)
      ? (obj.context as Record<string, unknown>)
      : null;

    if (
      machine === null ||
      stateToken === null ||
      version === null ||
      context === null
    )
      return error(
        RefusalCode.Malformed,
        "Snapshot is missing required fields (machine, version, state, context).",
      );

    if (machine !== this.def.id)
      return error(
        RefusalCode.UnknownMachine,
        `Snapshot machine '${machine}' does not match '${this.def.id}'.`,
      );

    let effState = stateToken;
    let effContext = clone(context);
    let effVersion = version;

    if (effVersion > this.def.version)
      return error(
        RefusalCode.VersionMismatch,
        `Snapshot version ${effVersion} is newer than definition version ${this.def.version}.`,
      );

    while (effVersion < this.def.version) {
      const migrate = this.def.migrations?.[effVersion];
      if (!migrate)
        return error(
          RefusalCode.VersionMismatch,
          `No migration from version ${effVersion} to ${this.def.version}.`,
        );
      const migrated = migrate(effState, effContext);
      effState = migrated.state;
      effContext = migrated.context;
      effVersion++;
    }

    if (!this.stateSet.has(effState))
      return error(
        RefusalCode.UnknownState,
        `Unknown state '${effState}'.`,
      );

    // A context the C# reader cannot read, or holding a value no store can hold, is malformed, as there. Read
    // before the copy, which turns a number outside the range of a double into null.
    if (unreadable.members.has("context"))
      return error(RefusalCode.Malformed, "The snapshot could not be read.");
    const unstorableValue = unstorable(
      version === this.def.version ? context : effContext,
    );
    if (unstorableValue != null)
      return error(RefusalCode.Malformed, unstorableValue);

    const contextError = this.validateContext(
      effState,
      effContext,
      fromServer,
    );
    if (contextError != null)
      return error(RefusalCode.InvalidContext, contextError);

    return {
      result: "ok",
      snapshot: {
        machine,
        version: this.def.version,
        state: effState,
        context: effContext,
      },
    };
  }

  /** Canonical JSON: fixed envelope order, context keys sorted (RFC 8785, ordinal), recursive. */
  serialize(snapshot: Snapshot): string {
    return (
      `{"machine":${JSON.stringify(snapshot.machine)}` +
      `,"version":${JSON.stringify(snapshot.version)}` +
      `,"state":${JSON.stringify(snapshot.state)}` +
      `,"context":${canonicalJson(snapshot.context)}}`
    );
  }

  canFire(snapshot: Snapshot, trigger: string, input?: unknown, facts?: Facts): boolean {
    if (!this.stateSet.has(snapshot.state)) return false;
    // An outcome or a timer is not an action a caller fires, as on the server.
    if (this.outcomeTriggers.has(trigger) || this.timerTriggers.has(trigger))
      return false;
    if (this.inputProblem(trigger, input) != null) return false;
    try {
      return this.def.transitions.some(
        (t) =>
          t.from === snapshot.state &&
          t.trigger === trigger &&
          guardPasses(t, snapshot.context, input, optionsOf(facts)),
      );
    } catch {
      return false;
    }
  }

  availableTriggers(snapshot: Snapshot): string[] {
    if (!this.stateSet.has(snapshot.state)) return [];
    // An outcome trigger is something the server applies when a train finishes, never an action to offer.
    const seen = new Set<string>();
    for (const t of this.def.transitions)
      if (t.from === snapshot.state && !this.outcomeTriggers.has(t.trigger))
        seen.add(t.trigger);
    return [...seen];
  }

  /**
   * The events that take `snapshot` to the state `target` with the fields event applied: what a client sends to bring
   * the server to where a page that ran ahead of it is. Breadth first, the fields event first and then `navigation` in
   * the order given, each through `advance`, never visiting a canonical wire twice, so every engine answers the same
   * plan. An edge on a custom rule this machine holds no handler for is not tried; when nothing else reaches the target,
   * the answer is `undetermined` with the first such edge. Never throws.
   */
  plan(snapshot: Snapshot, request: PlanRequest<S, T>): PlanResult<T> {
    return searchPlan(
      this as unknown as SnapshotMachine<string, string>,
      snapshot,
      request,
    ) as PlanResult<T>;
  }

  /** The language-neutral structure (sorted ordinally) — the value the cross-language golden compares. */
  describe(): {
    id: string;
    version: number;
    initialState: string;
    states: string[];
    triggers: string[];
    transitions: { from: string; trigger: string; to: string }[];
  } {
    const states = [...this.def.states].sort(ordinal);
    const triggers = [
      ...new Set(this.def.transitions.map((t) => t.trigger)),
    ].sort(ordinal);
    const transitions = this.def.transitions
      .map((t) => ({
        from: t.from,
        trigger: t.trigger,
        to: t.to,
      }))
      .sort(
        (a, b) =>
          ordinal(a.from, b.from) ||
          ordinal(a.trigger, b.trigger) ||
          ordinal(a.to, b.to),
      );
    return {
      id: this.def.id,
      version: this.def.version,
      initialState: this.def.initialState,
      states,
      triggers,
      transitions,
    };
  }

  private validateContext(
    state: string,
    context: Record<string, unknown>,
    fromServer = false,
  ): string | null {
    const validate = ownMember<ContextValidator>(this.def.contextValidators, state);
    if (!validate) return null;
    return fromServer ? validate(context, { fromServer }) : validate(context);
  }
}

const OUTCOME_BOUND_DETAIL = "This step is completed by the outcome of its work, not by an action.";
const TIMER_BOUND_DETAIL = "This step moves on by itself when its time is up, not by an action.";

/**
 * Why a caller may not send `trigger` to the machine `definition` describes, from any state, or null when it is an
 * event the machine declares: `OUTCOME_BOUND` for an invoked train's outcome, `TIMER_BOUND` for a timer and
 * `NO_TRANSITION` for a trigger with no edge at all, as `advance` refuses each. A client refuses these where they are
 * sent: the host serves no event for them.
 */
export function eventRefusal<S extends string, T extends string>(
  definition: MachineDefinition<S, T>,
  trigger: string,
): { code: RefusalCode; message: string } | null {
  if (definition.outcomeTriggers?.includes(trigger))
    return { code: RefusalCode.OutcomeBound, message: OUTCOME_BOUND_DETAIL };
  if (Object.values<MachineTimer | undefined>(definition.timers ?? {}).some((t) => t?.trigger === trigger))
    return { code: RefusalCode.TimerBound, message: TIMER_BOUND_DETAIL };
  if (!definition.transitions.some((t) => t.trigger === trigger))
    return { code: RefusalCode.NoTransition, message: `'${trigger}' is not an event of '${definition.id}'.` };
  return null;
}

// An input or a context built in memory, where no reader held it to MAX_NESTING, is refused before anything recurses
// over it, as the Rust engine refuses it: the input as INVALID_INPUT, the context as INVALID_CONTEXT. Null when neither.
function tooDeep(snapshot: Snapshot, input: unknown): AdvanceResult | null {
  if (input != null && nestsTooDeep(input))
    return rejected(RefusalCode.InvalidInput, `The input nests deeper than ${MAX_NESTING} arrays and objects.`);
  if (nestsTooDeep(snapshot.context))
    return rejected(RefusalCode.InvalidContext, `The context nests deeper than ${MAX_NESTING} arrays and objects.`);
  return null;
}

function rejected(reason: RefusalCode, detail: string): AdvanceResult {
  return { outcome: "rejected", reason, detail };
}

function error(code: RefusalCode, message: string): RehydrationResult {
  return { result: "error", code, message };
}

function guardPasses<S extends string, T extends string>(
  t: TransitionDefinition<S, T>,
  context: Record<string, unknown>,
  input: unknown,
  options: RuleOptions | undefined,
): boolean {
  return failure(t, context, input, options) === null;
}

// The ticks from 0001-01-01T00:00:00Z to 1970-01-01T00:00:00Z, where a Date counts from.
const UNIX_EPOCH_TICKS = 621_355_968_000_000_000n;

// What the guards read besides the context and the input, or undefined when the caller gave nothing.
function optionsOf(facts: Facts | undefined): RuleOptions | undefined {
  if (facts === undefined) return undefined;
  const now = nowOf(facts.now);
  return { ...(now === undefined ? {} : { now }), ...(facts.lookups === undefined ? {} : { lookups: facts.lookups }) };
}

// The time of the move in ticks, or undefined when the caller gave none, or a string that is no date-time with a zone,
// or an invalid Date.
function nowOf(now: Date | string | undefined): bigint | undefined {
  if (now instanceof Date)
    return Number.isNaN(now.getTime()) ? undefined : BigInt(now.getTime()) * 10_000n + UNIX_EPOCH_TICKS;
  return now === undefined ? undefined : (instantTicks(now) ?? undefined);
}

// Null when the edge's guard and every check hold; else the first that fails, with what the refusal says: the
// guard's message when the guard failed, else the failing check's. Stops at the first failure.
function failure<S extends string, T extends string>(
  t: TransitionDefinition<S, T>,
  context: Record<string, unknown>,
  input: unknown,
  options: RuleOptions | undefined,
): { message: string | undefined } | null {
  if (t.guard != null && !t.guard(context, input, options)) return { message: t.guardMessage };
  const check = (t.checks ?? []).find((c) => !c.guard(context, input, options));
  return check ? { message: check.message } : null;
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

/**
 * Accept any INTEGRAL JSON number in int32 range, matching C# (which widens for exactly this reason).
 * JSON has one number type, so 1, 1.0 and 1e0 are indistinguishable after parse; a non-integral or
 * out-of-range number is "missing/invalid", never a throw.
 */
function asInt(value: unknown): number | null {
  if (
    typeof value !== "number" ||
    !Number.isFinite(value) ||
    !Number.isInteger(value)
  )
    return null;
  if (value < -2147483648 || value > 2147483647) return null;
  return value;
}

/** The reference clone is a JSON round-trip — correct for the JSON-only snapshot contract. */
function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

/**
 * RFC 8785 §3.2.3: object members sorted by UTF-16 code unit (ordinal), recursively; arrays keep order. The text is
 * written member by member, because an object built in sorted order would still enumerate integer-like keys first
 * and would turn a "__proto__" key into its prototype.
 */
function canonicalJson(node: unknown): string {
  return canonicalValue(node, "") ?? "null";
}

// A value as JSON.stringify writes it, its members in canonical order: `toJSON` is called first, a hole or a function in
// an array is null, and a function, symbol or undefined member is left out. Undefined when the value is not written.
function canonicalValue(node: unknown, key: string): string | undefined {
  if (
    node !== null &&
    (typeof node === "object" || typeof node === "bigint") &&
    typeof (node as { toJSON?: unknown }).toJSON === "function"
  )
    node = (node as { toJSON(key: string): unknown }).toJSON(key);
  if (node === undefined || typeof node === "function" || typeof node === "symbol")
    return undefined;
  if (Array.isArray(node)) {
    const items: string[] = [];
    for (let i = 0; i < node.length; i++)
      items.push(canonicalValue(node[i], String(i)) ?? "null");
    return `[${items.join(",")}]`;
  }
  if (
    node !== null &&
    typeof node === "object" &&
    !(node instanceof Number || node instanceof String || node instanceof Boolean)
  ) {
    const record = node as Record<string, unknown>;
    const members: string[] = [];
    for (const member of Object.keys(record).sort(ordinal)) {
      const value = canonicalValue(record[member], member);
      if (value !== undefined) members.push(`${JSON.stringify(member)}:${value}`);
    }
    return `{${members.join(",")}}`;
  }
  return JSON.stringify(node);
}

/** UTF-16 code-unit comparison — the JS default, equal to C# StringComparer.Ordinal. */
function ordinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function errorMessage(e: unknown): string {
  return e instanceof Error ? e.message : String(e);
}
