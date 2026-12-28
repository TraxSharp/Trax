// Holds the home page's features demo (src/lib/feature-walk.ts) to what Trax derived: every phrase is on the line it
// names, every state change between two moments is a move the derived machine makes, and everything the screen shows
// (labels, the refusal, the reason) is the glossary's or the IR's. Run with `npm test`. When the shop's returns feature
// changes, derive it again in Trax.Samples/book/Shopfront, copy the files into src/data/feature-walk.json (the
// feature, the lexicon, access.txt, order-return.ir.json, host.json and glossary.json, each as it is on disk) and fix
// whatever this then fails on.
import { test } from "node:test";
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import data from "../src/data/feature-walk.json" with { type: "json" };
import { WALK, accessLines, derivedOf, featureBlocks, featureLines, inFeature, type WalkData } from "../src/lib/feature-walk.ts";

const walk = data as unknown as WalkData;
const ir = walk.machine.ir;
const glossary = walk.glossary.glossary;
const machine = glossary.machines["order-return"];
const line = (n: number) => walk.feature.text.split("\n")[n - 1];
const quoted = (n: number, i = 0) => [...line(n).matchAll(/"([^"]*)"/g)][i]?.[1];

const sampleDir = fileURLToPath(new URL(`../../Trax.Samples/${walk.sample}/`, import.meta.url));
test("the copied files are the shop's own", () => {
  assert.ok(existsSync(sampleDir), `Trax.Samples/${walk.sample} is missing`);
  const read = (p: string) => readFileSync(sampleDir + p, "utf8");
  assert.equal(walk.feature.text, read(walk.feature.file));
  assert.equal(walk.lexicon.text, read(walk.lexicon.file));
  assert.equal(walk.access.text, read(walk.access.file));
  assert.deepEqual(ir, JSON.parse(read(walk.machine.file)));
  assert.deepEqual(walk.host.host, JSON.parse(read(walk.host.file)));
  assert.deepEqual(glossary, JSON.parse(read(walk.glossary.file)));
});

test("every phrase is on the line it names, and the page shows that line", () => {
  const shown = new Set(featureLines(walk).map((l) => l.n));
  for (const s of WALK) {
    for (const m of s.marks) {
      assert.ok(line(m.line).includes(inFeature(m.phrase)), `"${m.phrase}" is not on line ${m.line}: ${line(m.line)}`);
      assert.ok(shown.has(m.line), `line ${m.line} is not shown`);
    }
  }
});

test("each card shows a run of the file's own lines, and the cards are in the file's order", () => {
  const blocks = featureBlocks(walk);
  for (const b of blocks) {
    for (const [i, l] of b.entries()) {
      assert.equal(l.text, line(l.n), `line ${l.n} is not the file's`);
      if (i > 0) assert.equal(l.n, b[i - 1].n + 1, `card at line ${b[0].n} skips from ${b[i - 1].n} to ${l.n}`);
    }
  }
  for (let i = 1; i < blocks.length; i++) assert.ok(blocks[i][0].n > blocks[i - 1][blocks[i - 1].length - 1].n, "cards out of order");
  // Notes on how the tests run are not behaviour, and name things a visitor has not met.
  for (const l of featureLines(walk)) assert.ok(!/^\s*[#@]/.test(l.text), `shows a comment or tag: ${l.text}`);
});

// A change of state between two moments must be one the machine makes: a move, an outcome's edge, or the start.
function moves(from: string | null, to: string | null): boolean {
  if (from === to) return true;
  if (from === null) return to === ir.initialState;
  if (ir.transitions.some((t) => t.from === from && t.to === to)) return true;
  return Object.values(ir.outcomes ?? {}).some((o) => o.state === from && o.edges.some((e) => e.to === to));
}

test("every state change from one moment to the next is a move the derived machine makes", () => {
  let prev: string | null = null;
  for (const [i, s] of WALK.entries()) {
    const now = s.ada.state;
    if (now) assert.ok(ir.states.includes(now), now);
    assert.ok(moves(prev, now), `moment ${i + 1}: Ada's return cannot go from ${prev} to ${now}`);
    for (const p of s.lit) if (p.startsWith("state:")) assert.ok(ir.states.includes(p.slice(6)), p);
    prev = now;
  }
});

test("every access line a moment lights or shows is in access.txt", () => {
  const lines = accessLines(walk);
  for (const s of WALK) {
    for (const p of s.lit) if (p.startsWith("access:")) assert.ok(lines.includes(p.slice(7)), p);
    if (s.derived.from === "access") for (const l of s.derived.lines) assert.ok(lines.includes(l), l);
  }
  for (const l of ["@customer: roles Customer", "order-return start: customer", "order-return Describe: customer, support", "order-return Send: customer, support", "view returns: customer, staff"])
    assert.ok(lines.includes(l), l);
});

test("a draft can be filled in or sent, and nothing else, so the app offers just those", () => {
  assert.deepEqual(ir.transitions.filter((t) => t.from === "Draft").map((t) => t.trigger).sort(), ["Describe", "Send"]);
  assert.equal(ir.initialState, "Draft");
});

test("sending needs a reason, and the refusal says what the feature says", () => {
  const send = ir.transitions.find((t) => t.trigger === "Send");
  assert.equal(`${send?.from} ${send?.to}`, "Draft Checking");
  assert.deepEqual(send?.guard, machine.guards?.hasReason.rule);
  assert.equal(send?.guardMessage, quoted(23));
  const told = WALK.find((s) => s.ada.told);
  assert.equal(told?.ada.told, send?.guardMessage);
  assert.equal(told?.ada.reason, "", "Ada is refused only while her return has no reason");
});

test("filling in keeps the return a draft and stores the order and reason the feature gives", () => {
  const describe = ir.transitions.find((t) => t.trigger === "Describe");
  assert.equal(`${describe?.from} ${describe?.to}`, "Draft Draft");
  assert.deepEqual(describe?.reduce, {
    reduce: "set",
    steps: [
      { field: "orderId", value: { input: "orderId" } },
      { field: "reason", value: { input: "reason" } },
    ],
  });
  assert.ok(WALK.some((s) => s.ada.orderId === quoted(10, 0) && s.ada.reason === quoted(10, 1)));
  assert.equal(quoted(12), quoted(10, 1));
  assert.equal(glossary.views.returns.fields.reason.from, "order-return.reason");
});

test("the order check runs while the return is checked, on the owner's id with the reason, and its answer decides the return", () => {
  const train = "Shopfront.Trains.ReturnOrder.IReturnOrderTrain";
  assert.equal(machine.invokes?.Checking.train, train);
  assert.deepEqual(walk.host.host.machines["order-return"].invokes?.Checking, { input: { customerId: "$owner", orderId: "orderId", reason: "reason" }, train });
  assert.ok(existsSync(sampleDir + "Shopfront.Core/Trains/ReturnOrder/Junctions/CheckTheOrderJunction.cs"));
  const done = ir.outcomes?.["Checking.done"];
  const to = (accepted: boolean) => done?.edges.find((e) => (e.guard as { value?: unknown } | undefined)?.value === accepted)?.to;
  assert.equal(to(true), "Accepted");
  assert.equal(to(false), "Refused");
  assert.deepEqual(ir.outcomes?.["Checking.failed"]?.edges, [{ to: "Unchecked" }]);
  assert.deepEqual(ir.outcomes?.["Checking.cancelled"]?.edges, [{ to: "Unchecked" }]);
});

test("the screen's labels are the ones the feature expects", () => {
  const status = glossary.views.returns.fields.status;
  assert.equal(status.from, "order-return.state");
  assert.equal(status.labels?.Checking, quoted(18));
  assert.equal(status.labels?.Accepted, quoted(35));
  assert.equal(status.labels?.Refused, quoted(44));
  assert.equal(status.labels?.Unchecked, quoted(61));
});

test("every moment shows derived text", () => {
  for (const s of WALK) assert.ok(derivedOf(walk, s.derived).text.length > 4, s.says);
});
