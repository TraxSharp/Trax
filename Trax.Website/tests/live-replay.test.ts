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
  timeOf,
  viewOf,
  type LiveRecordings,
} from "../src/lib/live-replay.ts";

const recording = data as unknown as LiveRecordings;
const s = recording.scenarios[0];
const moves = movesOf(s);
const end = s.events.at(-1)!.t;

test("the moves are Ada's five requests and Bo's attempt, back to back, in order", () => {
  assert.deepEqual(moves.map((m) => m.label), [
    "Open the checkout",
    "Bo, another customer, asks for her checkout",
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

test("both of Ada's screens are pushed every change, in the same order, ending placed", () => {
  const pushed = (screen: "laptop" | "phone") =>
    viewOf(s, screen, end).lines.filter((l) => l.kind === "pushed").map((l) => l.text);
  assert.deepEqual(pushed("laptop"), pushed("phone"));
  assert.ok(pushed("phone").length >= 5);
  assert.match(pushed("phone").at(-1) ?? "", /^Placed \(revision \d+\)$/);
  assert.equal(new Set(pushed("phone")).size, pushed("phone").length, "no two pushes read the same");
  assert.ok(viewOf(s, "phone", end).live);
  assert.equal(viewOf(s, "phone", -1).lines.length, 0);
});

test("her laptop shows what she sent and the order's progress; her phone only what it was pushed", () => {
  const laptop = viewOf(s, "laptop", end).lines;
  assert.equal(laptop.filter((l) => l.kind === "mine").at(-1)?.text, "Place order");
  assert.equal(laptop.filter((l) => l.kind === "system").at(-1)?.text, "Order done");
  assert.ok(viewOf(s, "phone", end).lines.every((l) => l.kind === "pushed"));
});

test("Bo asks twice and gets nothing of hers", () => {
  const bo = viewOf(s, "outsider", end).lines;
  assert.equal(bo.filter((l) => l.kind === "mine").length, 2);
  const answers = bo.filter((l) => l.kind === "refused");
  assert.equal(answers.length, 2);
  for (const a of answers) assert.doesNotMatch(a.text, /Sent her checkout/);
  assert.equal(viewOf(s, "outsider", end).live, false);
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
