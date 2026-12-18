import fs from "node:fs";
import { describe, expect, it } from "vitest";
import { SnapshotMachine } from "../machine";
import { differentialFile, irFile } from "../fixtures";
import type { Snapshot } from "../types";
import { machineFromIr, type IrDocument } from "./irMachine";

// The end-to-end cross-language, cross-representation proof: a TS machine built entirely from the IR (the
// artifact the C# source exports) reproduces the committed differential corpus, which was produced from the
// hand-written TS twin (and which the C# engine also matches). So IR-driven TS == hand-written TS == C#.

interface DifferentialCase {
  given: Snapshot;
  when: { trigger: string; input?: unknown };
  expect:
    | { outcome: "transitioned"; wire: string }
    | { outcome: "rejected"; reason: string };
}

describe("turnstile machine built from the IR", () => {
  const ir = JSON.parse(
    fs.readFileSync(irFile("turnstile"), "utf8"),
  ) as IrDocument;
  const machine = new SnapshotMachine(machineFromIr(ir));

  it("starts in the initial state with the schema-derived context", () => {
    const initial = machine.createInitialSnapshot();
    expect(initial.state).toBe("Locked");
    expect(initial.context).toEqual({});
  });

  it("reproduces the differential corpus (IR-driven == hand-written == C#)", () => {
    const corpus = JSON.parse(
      fs.readFileSync(differentialFile("turnstile"), "utf8"),
    ) as {
      cases: DifferentialCase[];
    };

    for (const c of corpus.cases) {
      const label = JSON.stringify(c.when);
      const result = machine.advance(c.given, c.when.trigger, c.when.input);

      if (c.expect.outcome === "transitioned") {
        expect(result.outcome, label).toBe("transitioned");
        if (result.outcome === "transitioned")
          expect(machine.serialize(result.snapshot), label).toBe(c.expect.wire);
      } else {
        expect(result.outcome, label).toBe("rejected");
        if (result.outcome === "rejected")
          expect(result.reason, label).toBe(c.expect.reason);
      }
    }
  });
});

describe("machine built from an IR with per-state invariants", () => {
  const ir: IrDocument = {
    id: "inv",
    version: 1,
    initialState: "Draft",
    states: ["Draft", "Done"],
    triggers: ["Finish"],
    committedStates: [],
    context: {
      Draft: {
        fields: [{ name: "body", type: "string", nullable: false, constraints: [] }],
      },
      Done: {
        fields: [{ name: "body", type: "string", nullable: false, constraints: [] }],
      },
    },
    inputs: {},
    invariants: {
      Done: { rule: "length", source: "context", field: "body", op: "gte", value: 6 },
    },
    transitions: [{ from: "Draft", trigger: "Finish", to: "Done" }],
  };
  const machine = new SnapshotMachine(machineFromIr(ir));
  const wire = (context: unknown) =>
    JSON.stringify({ machine: "inv", version: 1, state: "Done", context });

  it("enforces the schema AND the invariant on rehydrate", () => {
    expect(machine.rehydrate(wire({ body: "123456" })).result).toBe("ok");
    expect(machine.rehydrate(wire({ body: "short" })).result).not.toBe("ok");
    expect(machine.rehydrate(wire({ body: 5 })).result).not.toBe("ok");
  });
});

describe("machine built from an IR with a custom invariant", () => {
  const ir: IrDocument = {
    id: "priced",
    version: 1,
    initialState: "Cart",
    states: ["Cart"],
    triggers: [],
    committedStates: [],
    context: {
      Cart: {
        fields: [
          { name: "total", type: "integer", nullable: false, constraints: [] },
          { name: "note", type: "string", nullable: true, constraints: [] },
        ],
      },
    },
    inputs: {},
    invariants: {
      Cart: {
        rule: "all",
        rules: [
          { rule: "absent", source: "context", field: "note" },
          { rule: "custom", name: "priced:total" },
        ],
      },
    },
    transitions: [],
  };
  const wire = (context: unknown) =>
    JSON.stringify({ machine: "priced", version: 1, state: "Cart", context });
  const fromServer = { fromServer: true };

  it("refuses an unhandled custom rule, except on a snapshot the server sent", () => {
    const machine = new SnapshotMachine(machineFromIr(ir));
    expect(machine.rehydrate(wire({ total: 5, note: null })).result).not.toBe("ok");
    expect(machine.rehydrate(wire({ total: 5, note: null }), fromServer).result).toBe("ok");
  });

  it("still checks the shape and the built-in rules of a snapshot the server sent", () => {
    const machine = new SnapshotMachine(machineFromIr(ir));
    expect(machine.rehydrate(wire({ total: 5, note: "x" }), fromServer).result).not.toBe("ok");
    expect(machine.rehydrate(wire({ total: "5", note: null }), fromServer).result).not.toBe("ok");
  });

  it("evaluates a bound handler, on every read", () => {
    const machine = new SnapshotMachine(
      machineFromIr(ir, { "priced:total": (ctx) => ctx.total === 5 }),
    );
    expect(machine.rehydrate(wire({ total: 5, note: null })).result).toBe("ok");
    expect(machine.rehydrate(wire({ total: 6, note: null })).result).not.toBe("ok");
    expect(machine.rehydrate(wire({ total: 6, note: null }), fromServer).result).not.toBe("ok");
  });
});

describe("machine built from an IR with an effect edge", () => {
  const ir = JSON.parse(
    fs.readFileSync(irFile("checkout"), "utf8"),
  ) as IrDocument;

  it("names no server type on the edge", () => {
    const pay = ir.transitions.find((t) => t.trigger === "Pay");
    expect(pay?.effect).toEqual({ keyPrefix: "checkout:charge" });
  });

  it("treats an effect without a type as effect-bound", () => {
    // Without a declared record, an effect-bound trigger takes the receipt the effect runner hands it, and any
    // other trigger takes nothing. The edge carries only keyPrefix, so that alone must mark it.
    const withoutRecord: IrDocument = { ...ir, inputs: {} };
    const unbound: IrDocument = {
      ...withoutRecord,
      transitions: withoutRecord.transitions.map(({ effect: _, ...t }) => t),
    };
    const review: Snapshot = {
      machine: "checkout",
      version: 1,
      state: "Review",
      context: { currency: "USD", items: ["book"], receipt: null, total: 5 },
    };
    const receipt = { receipt: "rcpt_1" };

    expect(
      new SnapshotMachine(machineFromIr(withoutRecord)).canFire(
        review,
        "Pay",
        receipt,
      ),
    ).toBe(true);
    expect(
      new SnapshotMachine(machineFromIr(unbound)).canFire(
        review,
        "Pay",
        receipt,
      ),
    ).toBe(false);
  });
});

describe("the edges a machine built from the IR cannot predict", () => {
  const ir = {
    id: "review",
    version: 1,
    initialState: "Draft",
    initialContext: {},
    states: ["Approved", "Closed", "Draft", "Escalated"],
    triggers: ["Approve", "Close", "Edit", "Touch"],
    committedStates: [],
    context: {},
    inputs: {},
    invariants: { Closed: { rule: "all", rules: [{ rule: "custom", name: "closable" }] } },
    transitions: [
      { from: "Draft", trigger: "Edit", to: "Draft", reduce: { reduce: "custom", name: "count-edit" } },
      { from: "Draft", trigger: "Approve", to: "Approved", guard: { rule: "any", rules: [{ rule: "custom", name: "is-reviewer" }] } },
      { from: "Draft", trigger: "Approve", to: "Escalated" },
      { from: "Draft", trigger: "Close", to: "Closed" },
      { from: "Draft", trigger: "Touch", to: "Draft", reduce: { reduce: "keep" } },
    ],
  } as IrDocument;

  it("names each trigger whose edge rests on a custom rule with no handler", () => {
    expect(machineFromIr(ir).unpredictable).toEqual({ Draft: ["Edit", "Approve", "Close"] });
  });

  it("leaves out the ones whose handlers are bound", () => {
    const bound = machineFromIr(ir, { "is-reviewer": () => true, closable: () => true }, { "count-edit": (c) => c });
    expect(bound.unpredictable).toEqual({});
  });
});

describe("an IR that names a field no engine holds", () => {
  interface Loose {
    context: Record<string, { fields: { name: string }[] }>;
    transitions: { trigger: string; guard?: { field?: string }; reduce?: { steps?: { field: string; value: unknown }[] } }[];
  }
  const turnstile = () => JSON.parse(fs.readFileSync(irFile("turnstile"), "utf8")) as Loose;
  const coin = (ir: Loose) => ir.transitions.find((t) => t.trigger === "Coin")!;
  const load = (ir: Loose) => () => machineFromIr(ir as unknown as IrDocument);

  it.each(["__proto__", "constructor", "prototype", "a.__proto__"])("refuses a set step that writes %s", (name) => {
    const ir = turnstile();
    coin(ir).reduce!.steps![0].field = name;
    expect(load(ir)).toThrow(/cannot be read.*no engine holds/);
  });

  it("refuses a set step that copies the input field __proto__", () => {
    const ir = turnstile();
    coin(ir).reduce!.steps![0].value = { input: "__proto__" };
    expect(load(ir)).toThrow(/no engine holds/);
  });

  it("refuses a guard that reads one, and a context field named one", () => {
    const guarded = turnstile();
    coin(guarded).guard!.field = "constructor";
    expect(load(guarded)).toThrow(/no engine holds/);

    const named = turnstile();
    named.context.Unlocked!.fields[0]!.name = "prototype";
    expect(load(named)).toThrow(/no engine holds/);
  });

  it("keeps a field whose name only contains one", () => {
    const ir = turnstile();
    coin(ir).reduce!.steps![0].field = "my__proto__";
    expect(load(ir)).not.toThrow();
  });
});

describe("a move with a guard and a check after it, built from the IR", () => {
  const ir = JSON.parse(fs.readFileSync(irFile("gift"), "utf8")) as IrDocument;
  const machine = new SnapshotMachine(machineFromIr(ir));
  const cart = machine.createInitialSnapshot();

  it("takes the move when the guard and the check both hold", () => {
    const result = machine.advance(cart, "SetAddress", { address: "1 Main St", giftMessage: "Hi Ada" });
    expect(result).toMatchObject({ outcome: "transitioned", snapshot: { state: "Address" } });
  });

  it("says the guard's message when the guard fails", () => {
    const result = machine.advance(cart, "SetAddress", { address: "", giftMessage: "Happy birthday, Ada" });
    expect(result).toEqual({ outcome: "rejected", reason: "GUARD_FAILED", detail: "Give an address." });
  });

  it("says the check's own message when only the check fails", () => {
    const result = machine.advance(cart, "SetAddress", { address: "1 Main St", giftMessage: "Happy birthday, Ada" });
    expect(result).toEqual({
      outcome: "rejected",
      reason: "GUARD_FAILED",
      detail: "A gift message is at most 10 characters.",
    });
  });
});

describe("a guard that reads the time of the move, built from the IR", () => {
  const ir = JSON.parse(fs.readFileSync(irFile("window"), "utf8")) as IrDocument;
  const machine = new SnapshotMachine(machineFromIr(ir));
  const delivered = machine.createInitialSnapshot();

  it("reads a Date as the device's clock gives it", () => {
    expect(machine.canFire(delivered, "SendReturn", undefined, { now: new Date("2026-12-17T12:00:00Z") })).toBe(true);
    expect(machine.canFire(delivered, "SendReturn", undefined, { now: new Date("2026-12-21T12:00:00Z") })).toBe(false);
  });

  it("counts the rule as failed with no time, or a time without a zone, and says why", () => {
    expect(machine.advance(delivered, "SendReturn")).toEqual({
      outcome: "rejected",
      reason: "GUARD_FAILED",
      detail: "The return window has closed.",
    });
    expect(machine.canFire(delivered, "SendReturn", undefined, { now: "2026-12-17T12:00:00" })).toBe(false);
  });

  it("leaves a plan through the rule to the server", () => {
    expect(machineFromIr(ir).unpredictable?.Delivered).toEqual(["SendReturn"]);
  });
});

describe("a guard that reads a lookup, built from the IR", () => {
  const ir = JSON.parse(fs.readFileSync(irFile("lookup"), "utf8")) as IrDocument;
  const machine = new SnapshotMachine(machineFromIr(ir));
  const delivered = machine.createInitialSnapshot();
  const now = new Date("2026-12-17T12:00:00Z");

  it("reads the value the server's lookup gave for the move", () => {
    expect(machine.canFire(delivered, "SendReturn", undefined, { now, lookups: { deliveredAt: "2026-11-20T12:00:00Z" } })).toBe(true);
    expect(machine.canFire(delivered, "SendReturn", undefined, { now, lookups: { deliveredAt: "2026-11-01T12:00:00Z" } })).toBe(false);
  });

  it("counts the rule as failed when the twin has no value for the lookup, and leaves a plan to the server", () => {
    expect(machine.canFire(delivered, "SendReturn", undefined, { now })).toBe(false);
    expect(machineFromIr(ir).unpredictable?.Delivered).toEqual(["SendReturn"]);
  });

  it("refuses an IR whose state requirement reads a lookup", () => {
    const requiring = { ...ir, invariants: { Returning: { rule: "present", source: "lookup", field: "deliveredAt" } } } as IrDocument;
    expect(() => machineFromIr(requiring)).toThrow(/reads a lookup/);
  });
});
