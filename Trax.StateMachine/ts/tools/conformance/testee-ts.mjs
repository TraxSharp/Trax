import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { readLines } from "../../../conformance/run.mjs";
import { bundleModule } from "../lib/engine-loader.mjs";

// The TypeScript engine as a conformance testee (conformance/PROTOCOL.md): it builds each machine from the IR it is
// loaded with and answers through the package's public exports only.

const MISSING_DEPENDENCIES = 3;
const engineSrc = fileURLToPath(new URL("../../src", import.meta.url));

// The snapshot `canonical` writes: no machine of the kit is named "m", so its wire comes from a machine of its own.
const vectorIr = {
  id: "m",
  version: 1,
  initialState: "S",
  initialContext: {},
  states: ["S"],
  triggers: [],
  committedStates: [],
  context: { S: { fields: [] } },
  inputs: {},
  transitions: [],
};

// The handlers every testee binds (conformance/PROTOCOL.md): a custom guard named `throws`, which throws, and a custom
// reduction named `nests`, which sets the context's `deep` to 600 arrays nested one in another.
const kitGuards = {
  throws: () => {
    throw new Error("throws");
  },
};

// A value nested deeper than any reader takes, built here (PROTOCOL.md, tooDeep): 600 arrays.
const nested = () => {
  let deep = [];
  for (let i = 1; i < 600; i++) deep = [deep];
  return deep;
};

// A step's snapshot and input with the value tooDeep names nested 600 deep (PROTOCOL.md, advance).
const deepened = (r) => ({
  snapshot: r.tooDeep === "context" ? { ...r.snapshot, context: { ...r.snapshot.context, deep: nested() } } : r.snapshot,
  input: r.tooDeep === "input" ? nested() : r.input,
});

const kitReducers = {
  nests: (context) => ({ ...context, deep: nested() }),
};

/** A handler from one request to its answer, over `engine`, the package's exports. */
export function createTestee(engine) {
  const { SnapshotMachine, machineFromIr } = engine;
  const machines = new Map();
  const vectors = new SnapshotMachine(machineFromIr(vectorIr));

  const step = (core, result) =>
    result.outcome === "transitioned"
      ? { outcome: "transitioned", wire: core.serialize(result.snapshot) }
      : { outcome: "rejected", reason: result.reason };

  const handlers = {
    load: (r) => {
      const ir = r.tooDeep === "ir" ? { ...r.ir, initialContext: { ...r.ir.initialContext, deep: nested() } } : r.ir;
      machines.set(r.machine, new SnapshotMachine(machineFromIr(ir, kitGuards, kitReducers)));
      return { loaded: true };
    },
    advance: (r, core) =>
      step(core, core.advance(deepened(r).snapshot, r.trigger, deepened(r).input ?? undefined, { now: r.now, lookups: r.lookups })),
    outcome: (r, core) =>
      step(core, core.applyOutcome(deepened(r).snapshot, r.trigger, deepened(r).input ?? undefined, { now: r.now, lookups: r.lookups })),
    timer: (r, core) => step(core, core.applyTimer(deepened(r).snapshot, r.trigger)),
    rehydrate: (r, core) => {
      const result = core.rehydrate(r.text, r.fromServer === true ? { fromServer: true } : undefined);
      return result.result === "ok"
        ? { result: "ok", wire: core.serialize(result.snapshot) }
        : { result: "error", code: result.code };
    },
    serialize: (r, core) => ({ wire: core.serialize(r.snapshot) }),
    plan: (r, core) => {
      const deep = nested();
      const fields = r.fields ?? null;
      const snapshot = r.tooDeep === "context" ? { ...r.snapshot, context: { ...r.snapshot.context, deep } } : r.snapshot;
      return core.plan(snapshot, {
        target: r.target,
        fields: r.tooDeep === "input" && fields !== null ? { ...fields, input: deep } : fields,
        navigation: r.navigation,
        ...(r.maxDepth === undefined ? {} : { maxDepth: r.maxDepth }),
      });
    },
    canonical: (r) => {
      const context = r.context !== undefined
        ? JSON.parse(r.context)
        : r.stringUnits
          ? { s: String.fromCharCode(...r.stringUnits) }
          : { [String.fromCharCode(...r.keyUnits)]: 1 };
      return { wire: vectors.serialize({ machine: "m", version: 1, state: "S", context }) };
    },
    end: () => ({}),
  };

  return (request) => {
    const handle = handlers[request.op];
    if (!handle) return { id: request.id, unsupported: true };
    const core = request.machine === undefined ? undefined : machines.get(request.machine);
    if (request.op !== "load" && request.machine !== undefined && !core)
      return { id: request.id, error: `no machine ${request.machine} is loaded` };
    try {
      return { id: request.id, ...handle(request, core) };
    } catch (err) {
      return { id: request.id, error: err.message };
    }
  };
}

/** Bundles the engine's source, as the CLI's entrypoints do, and returns its exports. */
export const loadEngine = () => bundleModule(join(engineSrc, "index.ts"));

async function main() {
  let engine;
  try {
    engine = await loadEngine();
  } catch (err) {
    console.error(err.message);
    process.exit(/Could not load esbuild/.test(err.message) ? MISSING_DEPENDENCIES : 1);
  }
  const handle = createTestee(engine);
  for await (const line of readLines(process.stdin)) {
    const request = JSON.parse(line);
    process.stdout.write(`${JSON.stringify(handle(request))}\n`);
    if (request.op === "end") break;
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) await main();
