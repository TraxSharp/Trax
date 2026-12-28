// Plays every recorded checkout scenario through the landing page's player (src/lib/order-replay.ts) and checks what
// it ends up showing. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import data from "../src/data/order-recordings.json" with { type: "json" };
import { STATES, durationOf, eventsOf, trackAt, viewAt, type OrderRecordings, type Scenario } from "../src/lib/order-replay.ts";

const recordings = data as unknown as OrderRecordings;
const steps = recordings.train.steps;
const scenario = (key: Scenario["key"]): Scenario => {
  const s = recordings.scenarios.find((x) => x.key === key);
  assert.ok(s, `no ${key} scenario`);
  return s;
};
const end = (key: Scenario["key"]) => viewAt(recordings, scenario(key), durationOf(scenario(key)));
const codeLine = (n: number) => recordings.source.code.split("\n")[n - 1] ?? "";
const stepEvent = (key: Scenario["key"], step: string, status: string) =>
  eventsOf(scenario(key), steps).find((e) => e.kind === "junction" && e.step === step && e.status === status);

test("the recording has the four checkouts, each in time order", () => {
  assert.deepEqual(recordings.scenarios.map((s) => s.key).sort(), ["declined", "order", "out-of-stock", "pressed-twice"]);
  for (const s of recordings.scenarios) {
    assert.ok(s.title && s.caption, `${s.key} needs a title and a caption`);
    assert.ok(s.cart && s.cart.lines.length > 0 && s.cart.total > 0, `${s.key} needs its cart`);
    const ts = s.events.map((e) => e.t);
    assert.deepEqual(ts, [...ts].sort((a, b) => a - b), `${s.key} is not sorted by t`);
  }
});

test("a recording the recorder had to help says how", () => {
  assert.match(scenario("out-of-stock").injected ?? "", /supplier/);
  assert.equal(scenario("order").injected ?? null, null);
});

test("every line the page can light is a line of CheckoutMachine.cs that says what it lights", () => {
  const expect: Record<string, string> = {
    "state:Cart": "CheckoutState.Cart",
    "state:Address": "CheckoutState.Address",
    "state:Payment": "CheckoutState.Payment",
    "state:Placing": "CheckoutState.Placing",
    "state:Placed": "CheckoutState.Placed",
    "state:Failed": "CheckoutState.Failed",
    "event:setLines": "SetLines",
    "event:setAddress": "SetAddress",
    "event:choosePayment": "ChoosePayment",
    "event:placeOrder": "PlaceOrder",
    invoke: ".Invokes<",
  };
  for (const [key, text] of Object.entries(expect)) {
    const n = recordings.lines[key];
    assert.ok(typeof n === "number" && n > 0, `no line for ${key}`);
    assert.ok(codeLine(n).includes(text), `${key} lights line ${n}: ${codeLine(n)}`);
  }
});

test("an order goes through: every step completes once and the phone says the order is placed", () => {
  const view = end("order");
  assert.deepEqual(view.states.map((x) => x.label), ["Cart", "Address", "Payment", "Placing", "Placed"]);
  assert.deepEqual(view.junctions.map((j) => j.label), steps);
  assert.ok(view.junctions.every((j) => j.tone === "done"));
  assert.equal(view.phone.status, "Order placed");
  assert.equal(view.run?.status, "Completed");
  assert.equal(view.lit?.line, recordings.lines["state:Placed"]);
  assert.ok(view.progress.every((p) => p.tone === "done"));
  assert.equal(view.note, null);
});

test("while the workflow runs, the lit line is the one that starts it, and the phone follows the step", () => {
  const pay = stepEvent("order", "TakePaymentJunction", "running");
  assert.ok(pay);
  const view = viewAt(recordings, scenario("order"), pay.t);
  assert.equal(view.lit?.line, recordings.lines.invoke);
  assert.equal(view.lit?.tone, "running");
  assert.equal(view.trainLit?.step, "TakePaymentJunction");
  assert.equal(view.phone.status, "Taking payment");
  assert.equal(view.run?.status, "Running");
});

test("a declined card: payment fails, the checkout ends Failed, and nothing is charged", () => {
  const view = end("declined");
  assert.deepEqual(view.states.map((x) => x.label), ["Cart", "Address", "Payment", "Placing", "Failed"]);
  const pay = view.junctions.find((j) => j.label === "TakePaymentJunction");
  assert.equal(pay?.tone, "failed");
  assert.ok(!view.junctions.some((j) => j.label === "ConfirmOrderJunction"));
  assert.equal(view.phone.status, "Not placed");
  assert.match(view.phone.detail, /declined/);
  assert.match(view.phone.detail, /You were not charged/);
  assert.equal(view.run?.status, "Failed");
  assert.equal(view.lit?.line, recordings.lines["state:Failed"]);
  assert.equal(view.lit?.stage, "failed");
  assert.deepEqual(view.progress.map((p) => p.tone), ["done", "failed", "failed"]);
});

test("an item out of stock stops the order before the card is touched", () => {
  const view = end("out-of-stock");
  assert.equal(view.state, "Failed");
  const reserve = view.junctions.find((j) => j.label === "ReserveStockJunction");
  assert.equal(reserve?.tone, "failed");
  assert.ok(!view.junctions.some((j) => j.label === "TakePaymentJunction"));
  assert.match(view.phone.detail, /out of stock/);
  assert.match(view.phone.detail, /You were not charged/);
});

test("Place order pressed twice makes one order: the second press is answered from the first", () => {
  const s = scenario("pressed-twice");
  const places = eventsOf(s).filter((e) => e.kind === "request" && e.operation === "placeOrder");
  assert.equal(places.length, 2);
  assert.equal(new Set(places.map((e) => (e.kind === "request" ? e.requestId : ""))).size, 1);
  assert.equal(eventsOf(s).filter((e) => e.kind === "answer" && e.replayed).length, 1);
  const view = end("pressed-twice");
  assert.match(view.note ?? "", /pressed again/);
  assert.equal(view.states.filter((x) => x.label === "Placing").length, 1);
  assert.equal(view.junctions.filter((j) => j.label === "TakePaymentJunction").length, 1);
  assert.equal(view.state, "Placed");
});

test("nothing has arrived before the first event, and fields the player does not know are ignored", () => {
  const s = scenario("order");
  const before = viewAt(recordings, s, -1);
  assert.equal(before.state, null);
  assert.equal(before.lit, null);
  const extra = { ...s, events: s.events.map((e) => ({ ...e, somethingNew: 1 })) } as Scenario;
  assert.deepEqual(viewAt(recordings, extra, durationOf(extra)).states, end("order").states);
  assert.equal(viewAt(recordings, undefined, 1000).state, null);
});

test("the timeline is drawn in full before anything plays, every box empty", () => {
  const track = trackAt(recordings, scenario("order"), -1);
  assert.deepEqual(track.machine.map((s) => s.key), STATES);
  assert.deepEqual(track.train.map((s) => s.key), steps);
  assert.ok([...track.machine, ...track.train].every((s) => s.fill === 0 && s.tone === "idle" && !s.dimmed));
  assert.equal(track.starts.lit, false);
  assert.equal(track.outcome.lit, false);
});

test("Placing waits for the workflow, filling as its steps complete", () => {
  const s = scenario("order");
  const priced = stepEvent("order", "PriceCartJunction", "completed");
  const placed = eventsOf(s).find((e) => e.kind === "push" && e.state === "Placed");
  assert.ok(priced && placed);
  const track = trackAt(recordings, s, priced.t);
  const placing = track.machine.find((x) => x.key === "Placing");
  if (priced.t < placed.t) {
    assert.equal(placing?.tone, "waiting");
    assert.ok((placing?.fill ?? 0) >= 1 / steps.length);
    assert.equal(track.starts.lit, true);
    assert.equal(track.outcome.lit, false);
  }
  const done = trackAt(recordings, s, durationOf(s));
  assert.equal(done.outcome.lit, true);
  assert.equal(done.machine.find((x) => x.key === "Failed")?.dimmed, true);
  assert.ok(done.train.every((x) => x.tone === "done" && x.fill === 1));
});

test("a declined card: the outcome reads failed, so Failed, and the unreached step dims", () => {
  const s = scenario("declined");
  const done = trackAt(recordings, s, durationOf(s));
  assert.equal(done.outcome.text, "failed, so Failed");
  assert.equal(done.outcome.tone, "failed");
  assert.equal(done.machine.find((x) => x.key === "Placed")?.dimmed, true);
  assert.equal(done.train.find((x) => x.key === "ConfirmOrderJunction")?.dimmed, true);
  assert.equal(done.train.find((x) => x.key === "TakePaymentJunction")?.tone, "failed");
});

test("the phone speaks plainly: no revisions or internals on its face, one colour per stage", () => {
  for (const s of recordings.scenarios) {
    const view = viewAt(recordings, s, durationOf(s));
    for (const l of view.phone.lines) assert.doesNotMatch(l.text, /\brev\b|attempt|junction|manifest|withheld/i, `${s.key}: ${l.text}`);
    assert.doesNotMatch(view.phone.status + view.phone.detail, /\brev\b|manifest|junction/i);
  }
  const view = end("order");
  const told = view.phone.lines.map((l) => l.text);
  const expected = ["2 × Mug in your cart", "Address added", "Card added", "Order sent to the shop", "Your card was charged $24.00", "Order placed. Thank you."];
  assert.deepEqual(told.filter((t) => expected.includes(t)), expected);
  assert.deepEqual(view.phone.machine.map((m) => [m.label, m.at]), [
    ["Cart", "done"],
    ["Address", "done"],
    ["Payment", "done"],
    ["Placing", "done"],
    ["Placed", "current"],
  ]);
  assert.deepEqual(end("declined").phone.machine.map((m) => m.label), ["Cart", "Address", "Payment", "Placing", "Failed"]);
});

test("while the workflow runs, the step acting is lit in the workflow's own code, one Chain line per step", () => {
  const code = recordings.train.source?.code ?? "";
  for (const step of steps) assert.ok(code.includes(`Chain<${step}>`), `no Chain<${step}> in the workflow`);

  const s = scenario("order");
  const lit = new Set<string>();
  for (const e of eventsOf(s, steps)) {
    const view = viewAt(recordings, s, e.t);
    if (view.trainLit) lit.add(view.trainLit.step);
  }
  assert.deepEqual([...lit], steps);
  assert.equal(end("order").trainLit, null, "the run is over, so the machine's code shows again");
});
