// Checks the "one change" chart's data (src/data/one-change.json, written by Trax.Docs/tools/figures/draw.py) against
// the patches it counts, and against the docs figure drawn from the same counts. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import data from "../src/data/one-change.json" with { type: "json" };
import { changedOf, tokensOf, type Cost, type OneChange } from "../src/lib/one-change.ts";

const c = data as unknown as OneChange;
const repo = (path: string) => new URL(`../../${path}`, import.meta.url);
const changes = "Trax.Docs/tools/figures/changes";
const read = (path: string) => readFileSync(repo(path), "utf8");

// The lines a unified diff adds and removes in each file it touches, read here apart from draw.py.
function perFile(patch: string): Map<string, { added: number; removed: number }> {
  const files = new Map<string, { added: number; removed: number }>();
  let current: { added: number; removed: number } | undefined;
  for (const line of patch.split("\n")) {
    if (line.startsWith("diff ")) current = undefined;
    else if (line.startsWith("+++ ")) {
      current = { added: 0, removed: 0 };
      files.set(line.slice(4).split("\t")[0].trim(), current);
    } else if (line.startsWith("--- ") || !current) continue;
    else if (line.startsWith("+")) current.added++;
    else if (line.startsWith("-")) current.removed++;
  }
  return files;
}

function byHand(patch: string, generated: Set<string>): Cost {
  const hand = [...perFile(patch)].filter(([path]) => !generated.has(path));
  return {
    added: hand.reduce((n, [, f]) => n + f.added, 0),
    removed: hand.reduce((n, [, f]) => n + f.removed, 0),
    files: hand.length,
  };
}

const generatedOf = (folder: string) =>
  new Set(read(`${changes}/${folder}/generated.txt`).split("\n").filter((l) => l.trim()));

test("every count is the patch's own", () => {
  assert.equal(c.changes.length, 4);
  for (const x of c.changes) {
    const generated = generatedOf(x.folder);
    assert.deepEqual(x.trax, byHand(read(`${changes}/${x.folder}/trax.patch`), generated), `${x.folder}: run draw.py again`);
    assert.deepEqual(x.plain, byHand(read(`${changes}/${x.folder}/plain.patch`), new Set()), `${x.folder}: run draw.py again`);
  }
});

test("each side changes only its own shop, and only Trax has files a command wrote", () => {
  for (const x of c.changes) {
    for (const path of perFile(read(`${changes}/${x.folder}/trax.patch`)).keys())
      assert.ok(path.startsWith("Trax.Samples/book/Shopfront/"), `${x.folder}: ${path}`);
    for (const path of perFile(read(`${changes}/${x.folder}/plain.patch`)).keys())
      assert.ok(path.startsWith("Trax.Samples/book/ShopfrontPlain/"), `${x.folder}: ${path}`);
    for (const path of generatedOf(x.folder))
      assert.match(
        path,
        /^Trax\.Samples\/book\/Shopfront\/(machines|web\/src\/trax|tests\/Shopfront\.Tests\/Generated)\//,
        `${x.folder}: ${path} is not generated`,
      );
  }
});

test("a change where Trax costs more says why", () => {
  for (const x of c.changes)
    if (changedOf(x.trax) > changedOf(x.plain)) assert.ok(x.note, `${x.folder}: Trax costs more and the chart does not say why`);
});

test("the docs figure gives the same counts", () => {
  const svg = read("Trax.Docs/images/one-change.svg");
  for (const x of c.changes)
    for (const side of [x.plain, x.trax])
      assert.ok(
        svg.includes(`${changedOf(side)} lines in ${side.files} files`) && svg.includes(`+${side.added} -${side.removed}, ${side.files} files`),
        `${x.folder}: the figure gives other counts: run draw.py again`,
      );
});

test("tokens and files to read are counted wherever lines are", () => {
  for (const x of c.changes)
    for (const side of ["plain", "trax"] as const) {
      const cost = x[side];
      const d = x.detail[side];
      const where = `${x.folder} ${side}: run draw.py again`;
      // Tokens are matched across a removed line and the lines added after it, so one side may be 0 where the other
      // is not; together they are never 0 when a line changed.
      if (changedOf(cost) > 0) assert.ok(tokensOf(d) > 0, where);
      // A changed file that existed before is read, so there is something to read whenever a line was removed.
      if (cost.removed > 0) assert.ok(d.toRead.files > 0 && d.toRead.lines > 0, where);
      if (d.toRead.lines > 0) assert.ok(d.toRead.tokens > d.toRead.lines, where);
      assert.ok(d.toRead.files === 0 || d.toRead.lines > 0, where);
    }
});

test("the docs figure gives the same tokens and files to read", () => {
  const svg = read("Trax.Docs/images/one-change.svg");
  for (const x of c.changes)
    for (const d of [x.detail.plain, x.detail.trax])
      assert.ok(
        svg.includes(`${tokensOf(d)} tokens, read ${d.toRead.files} files`) &&
          svg.includes(`${tokensOf(d)} tokens, ${d.toRead.files} files to read (${d.toRead.lines} lines)`),
        `${x.folder}: the figure gives other counts: run draw.py again`,
      );
});
