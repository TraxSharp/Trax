// Plays the shop's recorded support agent through the landing page's player (src/lib/agent-replay.ts), and checks the
// recording against the shop it came from. Run with `npm test`.
//
// The recording holds nothing that depends on the run, and Trax.Samples' book/ShopfrontRecordings (trax-test
// book-recordings) fails unless what it records is this file byte for byte. These tests check the half the website can:
// that the file is the one line the recorder prints, and that what it quotes is in the shop as quoted.
import { test } from "node:test";
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import data from "../src/data/agent-recordings.json" with { type: "json" };
import { movesOf, statusLine, viewAt, type AgentRecordings } from "../src/lib/agent-replay.ts";

const recordings = data as unknown as AgentRecordings;
const shop = fileURLToPath(new URL("../../Trax.Samples/book/Shopfront/", import.meta.url));
const recorder = fileURLToPath(new URL("../../Trax.Samples/book/ShopfrontRecordings/tests/ShopfrontRecordings.Tests/", import.meta.url));
const read = (path: string) => readFileSync(path, "utf8");

test("the file is the one line the recorder prints, and the recorder compares it byte for byte", () => {
  const text = read(fileURLToPath(new URL("../src/data/agent-recordings.json", import.meta.url)));
  assert.ok(text.endsWith("\n") && !text.slice(0, -1).includes("\n"), "one line and a newline, as the recorder prints it");
  const recorderSource = read(recorder + "RecordingsTests.cs");
  assert.match(recorderSource, /"agent-recordings\.json"/);
  assert.match(recorderSource, /Is\.EqualTo\(text \+ "\\n"\)/, "the recorder no longer compares its copy with this file");
});

test("every quoted source is the shop's file as it is now", () => {
  for (const [key, source] of Object.entries(recordings.sources)) {
    assert.ok(existsSync(shop + source.file), `${key}: the shop has no ${source.file}`);
    assert.equal(source.code, read(shop + source.file), `${key}: ${source.file} changed since the recording; re-record it`);
  }
});

test("each rule quotes the shop's lines for its trigger: who may move it", () => {
  const expected: Record<string, [string, string]> = {
    describe: ["Trigger: Describe ", "Moved by: support"],
    send: ["Trigger: Send ", "Moved by: support"],
    accept: ["Trigger: Accept ", "Moved by: staff"],
  };
  assert.deepEqual(Object.keys(recordings.rules).sort(), Object.keys(expected).sort());
  for (const [operation, span] of Object.entries(recordings.rules)) {
    const lines = read(shop + recordings.sources[span.source].file).split("\n");
    const [first, last] = expected[operation];
    assert.ok(lines[span.from - 1]?.trimStart().startsWith(first), `${operation}: line ${span.from} is ${lines[span.from - 1]}`);
    assert.equal(lines[span.to - 1]?.trim(), last, `${operation}: line ${span.to}`);
  }
});

test("the caller and lane names match the shop's roles and states", () => {
  const roles = read(shop + "Shopfront.Core/Auth/Roles.cs");
  for (const c of recordings.clients) assert.match(roles, new RegExp(`public const string ${c.role} = "${c.role}";`));
  const glossary = JSON.parse(read(shop + "machines/from-features/glossary.json"));
  const states = Object.keys(glossary.machines["order-return"].states).sort();
  assert.deepEqual(recordings.lanes.flatMap((l) => l.states).sort(), states);
  // What Ada and Bo see is the view's label of the state the server holds.
  const labels: Record<string, string> = glossary.views.returns.fields.status.labels;
  for (const m of recordings.moves)
    for (const [who, rows] of Object.entries(m.views)) assert.deepEqual(rows.map((r) => r.status), [labels[m.return.state]], `move ${m.move}, ${who}`);
});

test("the agent fills in the return, is refused accepting it, and sends it; the check accepts it", () => {
  assert.equal(movesOf(recordings), 5);
  assert.deepEqual(recordings.moves.map((m) => `${m.by} ${m.operation}`), ["Ada start", "Sam describe", "Sam accept", "Sam send", "the shop check"]);
  assert.deepEqual(recordings.moves.map((m) => m.return.state), ["Draft", "Draft", "Draft", "Checking", "Accepted"]);
  const refused = recordings.moves[2];
  assert.equal(refused.answer.problem?.code, "FORBIDDEN");
  assert.equal(refused.answer.state, null);
  const sam = viewAt(recordings, 4).clients.find((c) => c.name === "Sam");
  assert.deepEqual(sam?.log.map((l) => l.line), [
    "describe ok, Draft",
    `accept refused FORBIDDEN: ${refused.answer.problem?.message}`,
    "send ok, Checking",
  ]);
});

test("the server records each of the agent's moves on the return, the refusal among them", () => {
  const samsReads = (move: number) => viewAt(recordings, move).reads.filter((r) => r.reader === "Sam").map((r) => r.via);
  assert.deepEqual(samsReads(1), []);
  assert.deepEqual(samsReads(2), ["move:Describe"]);
  assert.deepEqual(samsReads(3), ["move:Describe", "refused:Accept"]);
  assert.deepEqual(samsReads(5), ["move:Describe", "refused:Accept", "move:Send"]);
});

test("the refused move lights the return and shows the staff-only rule", () => {
  const view = viewAt(recordings, 3);
  assert.deepEqual(view.ret?.refused, { by: "Sam", operation: "accept" });
  assert.equal(view.ret?.movedBy, "Sam");
  assert.equal(view.rule?.allowed, false);
  assert.ok(view.rule?.lines.some((l) => l.trim() === "Moved by: staff"));
  assert.match(view.rule?.message ?? "", /^FORBIDDEN: /);
  assert.equal(viewAt(recordings, 4).rule?.allowed, true);
  assert.equal(viewAt(recordings, 1).rule, null, "Ada's own start quotes no rule");
});

test("every move has a caption, none longer than the toolbar keeps room for, and none names a train", () => {
  for (const m of recordings.moves) {
    assert.ok(m.caption, `move ${m.move}`);
    assert.ok(m.caption.length <= 180, `move ${m.move}: ${m.caption.length} characters`);
    assert.doesNotMatch(m.caption, /\b(train|junction|book|Shopfront)s?\b/i);
    assert.equal(viewAt(recordings, m.move).caption, m.caption);
  }
});

test("a status line is the operation and what came of it", () => {
  const m = recordings.moves[1];
  assert.equal(statusLine(m), "describe ok, Draft");
});
