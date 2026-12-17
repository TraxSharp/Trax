// Plays the recorded fraud checks (src/data/fraud-recordings.json) through src/lib/fraud-replay.ts and holds the rules
// the page states to the shop's own files. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import data from "../src/data/fraud-recordings.json" with { type: "json" };
import { CANDIDATE_FROM, LIVE_FROM, durationOf, held, stepsAt, endedAt, type FraudRecordings } from "../src/lib/fraud-replay.ts";

const recordings = data as unknown as FraudRecordings;
const shop = (path: string) => readFileSync(new URL(`../../Trax.Samples/book/Shopfront/${path}`, import.meta.url), "utf8");

test("the page's two rules are the shop's", () => {
  assert.match(shop("Shopfront.Core/Fraud/FraudRules.cs"), new RegExp(`risk\\.FirstOrder && risk\\.Total >= ${LIVE_FROM}m`));
  assert.match(shop("Shopfront.Core/Fraud/StricterFraudRules.cs"), new RegExp(`risk\\.FirstOrder && risk\\.Total >= ${CANDIDATE_FROM}m`));
  assert.match(shop("Shopfront.Core/Trains/PlaceOrder/PlaceOrderTrain.cs"), /\.Shadow<ICandidateFraudDecider>\(\)/);
});

test("each recorded decision is what the two rules say for that total", () => {
  assert.equal(recordings.scenarios.length, 3);
  for (const s of recordings.scenarios) {
    const total = s.cart.total;
    assert.equal(s.decision.live, total >= LIVE_FROM ? 1 : 0, `${s.key}: live`);
    assert.equal(s.decision.candidate, total >= CANDIDATE_FROM ? 1 : 0, `${s.key}: candidate`);
    assert.equal(s.decision.agrees, s.decision.live === s.decision.candidate, `${s.key}: agrees`);
  }
  assert.ok(recordings.scenarios.some((s) => !s.decision.agrees), "one order shows the rules disagreeing");
});

test("a held order is refused and charged nothing; the others are placed", () => {
  for (const s of recordings.scenarios) {
    const end = stepsAt(s, durationOf(s));
    assert.equal(endedAt(s, durationOf(s)), held(s) ? "Failed" : "Placed", s.key);
    if (held(s)) {
      assert.deepEqual(end.map((x) => x.key), ["PriceCartJunction", "AssessRiskJunction", "RefuseOrderJunction"]);
      assert.equal(end.at(-1)?.state, "failed");
    } else {
      assert.ok(end.every((x) => x.state === "done"), `${s.key}: ${JSON.stringify(end)}`);
    }
  }
});

test("before Place order nothing is lit", () => {
  for (const s of recordings.scenarios) assert.ok(stepsAt(s, -1).every((x) => x.state === "idle"));
});
