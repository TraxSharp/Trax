// Plays the recorded live checkout (src/data/live-recordings.json) through src/lib/live-replay.ts. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import data from "../src/data/live-recordings.json" with { type: "json" };
import {
  busy,
  describe,
  focusOf,
  movesOf,
  playedAt,
  shownStep,
  outsiderOf,
  pageOf,
  timeOf,
  type LiveRecordings,
} from "../src/lib/live-replay.ts";

const recording = data as unknown as LiveRecordings;
const s = recording.scenarios[0];
const moves = movesOf(s);
const end = s.events.at(-1)!.t;

test("the moves are Ada's five requests and Grace's attempt, back to back, in order", () => {
  assert.deepEqual(moves.map((m) => m.label), [
    "Open the checkout",
    "Grace, another customer, asks for Ada's checkout",
    "Put 1 × Mug in the cart",
    "Send it to 1 Main St",
    "Pay by card",
    "Place order",
  ]);
  moves.forEach((m, i) => assert.equal(m.from, i === 0 ? 0 : moves[i - 1].to));
  assert.equal(moves.at(-1)!.to, end);
});

test("a move plays at the recorded pace and stops where the next one starts", () => {
  const p = { done: 3, startedAt: 1000 };
  assert.equal(timeOf(moves, p, 1000), moves[2].from);
  assert.ok(busy(moves, p, 1100));
  assert.equal(timeOf(moves, p, 1e9), moves[2].to);
  assert.equal(busy(moves, p, 1e9), false);
  assert.equal(timeOf(moves, null, 5), -1);
});

test("both of Ada's screens end on the placed order, with what she filled in", () => {
  for (const screen of ["laptop", "phone"] as const) {
    const page = pageOf(s, screen, end);
    assert.ok(page.live, screen);
    assert.equal(page.state, "Placed", screen);
    assert.deepEqual(page.cart.map((l) => `${l.quantity} ${l.name}`), ["1 Mug"], screen);
    assert.equal(page.address, "1 Main St", screen);
    assert.equal(page.payment, "Card", screen);
  }
  const blank = pageOf(s, "phone", -1);
  assert.equal(blank.state, null);
  assert.equal(blank.live, false);
});

test("a screen shows a change only once it is pushed there, and each push's revision", () => {
  const pushes = s.events.filter((e) => e.kind === "push" && e.screen === "phone");
  const revisions = pushes.map((p) => pageOf(s, "phone", p.t).revision);
  assert.deepEqual(revisions, [...revisions].sort((x, y) => (x ?? 0) - (y ?? 0)));
  assert.equal(new Set(revisions).size, revisions.length);
  // Just before the push that carries her address, the phone does not have it yet.
  const addressed = pushes.find((p) => p.state === "Address")!;
  assert.equal(pageOf(s, "phone", addressed.t - 1).address, null);
  assert.equal(pageOf(s, "phone", addressed.t).address, "1 Main St");
});

test("her laptop lights the button she pressed while its request is out, and shows the order's progress", () => {
  const place = s.events.find((e) => e.kind === "request" && e.operation === "placeOrder")!;
  assert.deepEqual(pageOf(s, "laptop", place.t + 1).action, { label: "Place order", pressed: true });
  // The move before ends at the moment she presses it, and then it is not pressed yet.
  assert.deepEqual(pageOf(s, "laptop", place.t).action, { label: "Place order", pressed: false });
  assert.equal(pageOf(s, "laptop", end).action, null);
  assert.equal(pageOf(s, "laptop", end).order, "Order placed");
  assert.equal(pageOf(s, "phone", end).action, null);
});

test("Grace asks twice and gets nothing of Ada's", () => {
  const { asks } = outsiderOf(s, end);
  assert.equal(asks.length, 2);
  for (const a of asks) {
    assert.ok(a.answer);
    assert.doesNotMatch(a.answer, /Sent Ada's checkout/);
  }
  assert.ok(outsiderOf(s, -1).asks.length === 0);
});

test("the log describes every event, and the code panel follows the checkout and the order", () => {
  const played = playedAt(s, end);
  assert.ok(played.every((e) => e.kind !== "junction"));
  for (const e of played) assert.ok(describe(e).title.length > 0, e.kind);
  const files = new Set(played.map((e) => focusOf(recording, e)?.file).filter(Boolean));
  assert.deepEqual([...files].sort(), ["CheckoutMachine.cs", "PlaceOrderTrain.cs"]);
  const start = played.find((e) => e.kind === "request" && e.operation === "start")!;
  const line = focusOf(recording, start)!.line;
  assert.match(recording.source.code.split("\n")[line], /Start</);
});

test("the page shows no step by its class name", () => {
  for (const e of playedAt(s, end)) assert.doesNotMatch(describe(e).title, /Junction/);
  assert.equal(shownStep("PriceCartJunction"), "PriceCart");
});
