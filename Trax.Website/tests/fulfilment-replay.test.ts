// Plays the recorded fulfilment crash (src/data/fulfilment-recordings.json) through src/lib/fulfilment-replay.ts and
// checks what the page ends up showing, and that the workflow it names is the shop's. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import data from "../src/data/fulfilment-recordings.json" with { type: "json" };
import { COLUMNS, cellAt, durationOf, labelsAt, waitCutAt, workerAt, type FulfilmentRecording } from "../src/lib/fulfilment-replay.ts";

const recording = data as unknown as FulfilmentRecording;
const end = durationOf(recording);

test("the recording quotes FulfilOrderTrain.cs as the shop has it", () => {
  const file = readFileSync(new URL(`../../Trax.Samples/book/Shopfront/${recording.source.file}`, import.meta.url), "utf8");
  assert.equal(recording.source.code, file);
  assert.match(file, /\.Chain<BuyLabelJunction>\(\)\s*\n\s*\/\/[^\n]*\n\s*\.Checkpoint<ShippingLabel>\(\)\s*\n\s*\.Chain<PackOrderJunction>\(\)/);
});

test("the events are in time order", () => {
  const ts = recording.events.map((e) => e.t);
  assert.deepEqual(ts, [...ts].sort((a, b) => a - b));
});

test("the first run is cut short while it packs, after buying the label and keeping it", () => {
  const first = COLUMNS.map((c) => cellAt(recording, 1, c, end));
  assert.deepEqual(first, ["done", "done", "done", "done", "interrupted"]);
});

test("the resumed run only packs, and one label is bought in all", () => {
  const second = COLUMNS.map((c) => cellAt(recording, 2, c, end));
  assert.deepEqual(second, ["skipped", "skipped", "skipped", "skipped", "done"]);
  assert.equal(labelsAt(recording, end), 1);
  assert.equal(recording.labelsBought, 1);
});

test("the worker is killed, then started again, and the wait the page cuts is the hub's", () => {
  const killed = recording.events.find((e) => e.kind === "worker" && e.state === "killed");
  assert.ok(killed);
  assert.equal(workerAt(recording, killed.t), "killed");
  assert.equal(workerAt(recording, end), "running");
  assert.ok(waitCutAt(recording, end) > 30_000, "the hub waited out its stale timeout");
  assert.match(recording.events.find((e) => e.kind === "failed")?.reason ?? "", /stale/);
});
