// Plays the recorded live checkout (src/data/live-recordings.json) through src/lib/live-replay.ts. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import data from "../src/data/live-recordings.json" with { type: "json" };
import { durationOf, outsiderAt, pushedAt, sentAt, type LiveRecordings } from "../src/lib/live-replay.ts";

const s = (data as unknown as LiveRecordings).scenarios[0];
const end = durationOf(s);

test("both screens are pushed every change, in the same order, ending placed", () => {
  const laptop = pushedAt(s, "laptop", end).map((l) => l.text);
  const phone = pushedAt(s, "phone", end).map((l) => l.text);
  assert.deepEqual(laptop, phone);
  assert.ok(laptop.length >= 5);
  assert.match(laptop.at(-1) ?? "", /^Placed/);
});

test("the other customer asks twice and gets nothing of hers", () => {
  const lines = outsiderAt(s, end);
  assert.equal(lines.filter((l) => l.tone === "sent").length, 2);
  const answers = lines.filter((l) => l.tone === "refused");
  assert.equal(answers.length, 2);
  for (const a of answers) assert.doesNotMatch(a.text, /Sent her checkout/);
  assert.ok(answers.some((a) => /may watch/.test(a.text)));
});

test("her last action is placing the order", () => {
  assert.deepEqual(
    sentAt(s, end).map((l) => l.text).at(-1),
    "Place order",
  );
});
