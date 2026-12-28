// Checks the "written twice" chart's data (src/data/written-twice.json, written by Trax.Docs/tools/figures/draw.py)
// against the files it counts, and against the docs figure drawn from the same counts. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import data from "../src/data/written-twice.json" with { type: "json" };
import { linesOf, shortPath, totalOf, type WrittenTwice } from "../src/lib/written-twice.ts";

const w = data as unknown as WrittenTwice;
const repo = (path: string) => new URL(`../../${path}`, import.meta.url);
const wcLines = (text: string) => text.split("\n").length - (text.endsWith("\n") ? 1 : 0);

test("every count is the file's own line count, as wc -l gives it", () => {
  for (const f of [...w.rows.flatMap((r) => [...r.plain.files, ...r.trax.files]), ...w.generated]) {
    assert.ok(existsSync(repo(f.path)), `${f.path} is gone: run draw.py again`);
    const lines = wcLines(readFileSync(repo(f.path), "utf8"));
    if (f.part) assert.ok(f.lines <= lines, `${f.path}: part of a file cannot be longer than the file`);
    else assert.equal(f.lines, lines, `${f.path} changed: run python3 Trax.Docs/tools/figures/draw.py Trax.Docs/images`);
  }
});

test("every row counts files on both sides, and no file is counted twice", () => {
  for (const row of w.rows) {
    assert.ok(row.plain.files.length > 0, `${row.job}: no plain files`);
    assert.ok(row.trax.files.length > 0, `${row.job}: no Trax files`);
  }
  const paths = [...w.rows.flatMap((r) => [...r.plain.files, ...r.trax.files]), ...w.generated].map((f) => f.path);
  assert.equal(new Set(paths).size, paths.length);
});

test("the plain side uses no Trax package", () => {
  for (const row of w.rows)
    for (const f of row.plain.files) {
      assert.ok(f.path.startsWith("Trax.Samples/book/ShopfrontPlain/"), f.path);
      assert.doesNotMatch(readFileSync(repo(f.path), "utf8"), /\busing Trax\.|@traxsharp\//, f.path);
    }
});

test("the docs figure gives the same totals", () => {
  const svg = readFileSync(repo("Trax.Docs/images/with-and-without.svg"), "utf8");
  assert.ok(svg.includes(`In all, ${totalOf(w, "plain")} lines against ${totalOf(w, "trax")}.`), "run draw.py again");
  for (const row of w.rows) assert.ok(svg.includes(`>${linesOf(row.plain)}<`), `${row.job}: plain count not in the figure`);
});

test("a path is shown from the folder that tells the two sides apart", () => {
  assert.equal(shortPath("Trax.Samples/book/Shopfront/features/returns.feature"), "features/returns.feature");
  assert.equal(shortPath("Trax.Samples/book/ShopfrontPlain/web/src/api/returns.ts"), "web/src/api/returns.ts");
});

test("the README and the docs front page give the same totals", () => {
  const plain = String(totalOf(w, "plain"));
  const trax = String(totalOf(w, "trax"));
  for (const page of ["README.md", "Trax.Docs/index.md"]) {
    const text = readFileSync(repo(page), "utf8");
    assert.ok(text.includes(plain) && text.includes(trax), `${page} gives other totals: say ${plain} and ${trax}`);
  }
});
