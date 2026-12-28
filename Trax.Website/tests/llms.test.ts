// The llms.txt preamble (src/lib/site.ts), the first thing an agent reads about Trax: every package it names is one
// the Packages page lists with its nuget.org link, so a package that was renamed or removed cannot stay named there.
// Run with `npm test`, which syncs Trax.Docs into .docs-cache first.
import { test } from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { LLMS_PREAMBLE, SITE_URL } from "../src/lib/site.ts";

const PACKAGES_PAGE = path.join(process.cwd(), ".docs-cache", "reference", "packages.md");

/** The packages `text` names, dotted (`Trax.Api.Dashboard`), that `page` does not list with their nuget.org link. */
function unlisted(text: string, page: string): string[] {
  const listed = new Set(
    [...page.matchAll(/\[(Trax(?:\.[A-Za-z]+)+)\]\(https:\/\/www\.nuget\.org\/packages\/\1\)/g)].map((m) => m[1])
  );
  return [...text.matchAll(/\bTrax(?:\.[A-Z][A-Za-z]*)+/g)].map((m) => m[0]).filter((p) => !listed.has(p));
}

test("every package the llms.txt preamble names is on the Packages page", () => {
  const page = fs.readFileSync(PACKAGES_PAGE, "utf8");
  assert.ok(/\bTrax\.[A-Z]/.test(LLMS_PREAMBLE), "the preamble names no package, so this checks nothing");
  assert.deepEqual(unlisted(LLMS_PREAMBLE, page), [], "the preamble names a package reference/packages.md does not list");
});

test("the preamble points at the Packages page", () => {
  assert.ok(LLMS_PREAMBLE.includes(`${SITE_URL}/docs/reference/packages`));
});

test("a package the page does not list is reported", () => {
  const page = "| [Trax.Core](https://www.nuget.org/packages/Trax.Core) | Trains |";
  assert.deepEqual(unlisted("Trax.Core, Trax.Dashboard and Trax, the name.", page), ["Trax.Dashboard"]);
});
