// Plays the shop's recorded refund through the landing page's player (src/lib/refund-replay.ts) and checks what it
// ends up showing. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import data from "../src/data/refund-recordings.json" with { type: "json" };
import {
  advance,
  badgeOf,
  begin,
  keyOf,
  lineOf,
  phaseOf,
  shownName,
  trackOf,
  modelCallsOf,
  withCheckpointPauses,
  CHECKPOINT,
  CHECKPOINT_PAUSE_MS,
  type Playback,
  type Recording,
} from "../src/lib/refund-replay.ts";

const recordings = data.recordings as Recording[];
const sources = data.sources as Record<string, { file: string; code: string }>;
const raw = recordings.find((r) => r.key === keyOf("mug", "payingThenEmailing"));
assert.ok(raw, "no recording of the mug's refund");
const recording = withCheckpointPauses(raw);

const badges = (p: Playback, attemptIndex: number) => {
  const attempt = p.attempts[attemptIndex];
  return Object.values(attempt.steps)
    .map((s) => badgeOf(p, attempt, s)?.text)
    .filter(Boolean);
};

test("the refund fails while refunding, then while emailing, and the third attempt completes", () => {
  const done = advance(begin(recording), Infinity);
  assert.equal(phaseOf(done), "done");
  assert.deepEqual(done.attempts.map((a) => a.trainState), ["FAILED", "FAILED", "COMPLETED"]);
  assert.deepEqual(done.attempts.map((a) => a.failureJunction ?? null), [
    "IssueRefundJunction",
    "EmailCustomerJunction",
    null,
  ]);
});

test("the second attempt replays both answers, and the third starts at the checkpoint and asks nothing", () => {
  const done = advance(begin(recording), Infinity);
  assert.deepEqual(badges(done, 0), ["model asked", "model asked"]);
  assert.deepEqual(badges(done, 1), ["replayed: model not asked", "replayed: model not asked"]);
  assert.deepEqual(Object.values(done.attempts[2].steps).map((s) => s.name), [CHECKPOINT.before]);
});

test("it waits out a backoff after each failure", () => {
  const backoff = recording.events.find((e) => e.type === "fork" && e.at === "backoff");
  assert.ok(backoff);
  assert.equal(phaseOf(advance(begin(recording), backoff.t)), "breaks");
});

test("the timeline: the first attempt never reaches the checkpoint, the second saves it, the third restores it", () => {
  const done = advance(begin(recording), Infinity);
  const lanes = trackOf(recording, done, Infinity);
  assert.equal(lanes.length, 3);
  const at = lanes[0].slots.findIndex((s) => s.label === CHECKPOINT.label);
  assert.ok(at > 0);
  assert.deepEqual(lanes.map((l) => l.slots[at].tone), ["idle", "saved", "restored"]);
  assert.equal(lanes[1].slots.at(-1)?.tone, "failed");
  assert.ok(lanes[2].slots.slice(0, at).every((s) => s.tone === "restored"));
  assert.equal(lanes[2].slots.at(-1)?.tone, "done");
  assert.deepEqual(lanes.map((l) => l.status?.text), ["Crashed", "Crashed", "Recovered"]);

  // Steps are shown by name without the Junction suffix.
  assert.deepEqual(lanes[0].slots.map((s) => s.label), [
    "LoadRefundCase",
    "WhatWentWrong?",
    "RefundWithoutACheck?",
    "RefundInFull",
    "IssueRefund",
    "Checkpoint",
    "EmailCustomer",
  ]);

  // Before anything plays, every box is drawn and empty.
  const empty = trackOf(recording, null, 0);
  assert.ok(empty.every((lane) => lane.slots.every((s) => s.tone === "idle" && s.fill === 0)));
});

test("the player holds at the checkpoint so it can be seen, and the box fills while it does", () => {
  const marks = recording.events.filter((e) => e.type === "checkpoint");
  // Only the second attempt stores it: the first fails before it, the third starts from it.
  assert.equal(marks.length, 1);
  assert.equal(recording.events.at(-1)!.t, raw.events.at(-1)!.t + CHECKPOINT_PAUSE_MS);

  const at = marks[0].t;
  const mid = advance(begin(recording), at + CHECKPOINT_PAUSE_MS / 2);
  const email = Object.values(mid.attempts[1].steps).find((s) => s.name === CHECKPOINT.before);
  assert.equal(email, undefined, "the email waits for the checkpoint");
  const box = trackOf(recording, mid, at + CHECKPOINT_PAUSE_MS / 2)[1].slots.find((s) => s.label === CHECKPOINT.label)!;
  assert.equal(box.note, "saving");
  assert.ok(box.fill > 0.4 && box.fill < 0.6, String(box.fill));
});

test("the model panel shows each question as asked and each answer as given, and the one it waits on", () => {
  const done = advance(begin(recording), Infinity);
  const calls = modelCallsOf(done);
  assert.deepEqual(calls.map((c) => `${c.attempt} ${c.questionKey}`), [
    "attempt 1 WhatWentWrong",
    "attempt 1 RefundWithoutACheck",
    "attempt 2 WhatWentWrong",
    "attempt 2 RefundWithoutACheck",
  ]);
  assert.equal(calls[0].question?.instructions, "Why is the customer sending this order back?");
  assert.deepEqual(calls[0].question?.options?.map((o) => o.name), ["OurMistake", "ChangedMind"]);
  assert.match(calls[0].answer ?? "", /^OurMistake, \d+% sure$/);
  assert.match(calls[1].answer ?? "", /^93% yes: the Yes path$/);
  assert.equal(calls[1].model, "shopfront-return-reader");
  assert.ok(calls.slice(2).every((c) => c.badge?.tone === "replay"));

  // Between the case loading and the first answer, the panel waits on the first question.
  const loaded = recording.events.find(
    (e) => e.type === "step" && e.step.name === "LoadRefundCaseJunction" && e.step.state === "COMPLETED",
  )!;
  const waiting = modelCallsOf(advance(begin(recording), loaded.t));
  assert.equal(waiting.at(-1)?.state, "waiting");
  assert.equal(waiting.at(-1)?.questionKey, "WhatWentWrong");
});

test("the code panel finds every step the recording shows in the refund's source", () => {
  const code = sources[recording.scenario].code;
  for (const e of recording.events)
    if (e.type === "step") assert.ok(lineOf(code, e.step) >= 0, `${e.step.kind} ${e.step.name} ${e.step.answer ?? ""}`);
});

test("a step's shown name drops only a trailing Junction", () => {
  assert.equal(shownName("IssueRefundJunction"), "IssueRefund");
  assert.equal(shownName("Checkpoint"), "Checkpoint");
  assert.equal(shownName("Junction"), "Junction");
});
