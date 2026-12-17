// Holds the home page's "Adding Trax to an app you already have" answers (src/lib/adopting.ts) to the docs they cite.
// Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import { answers } from "../src/lib/adopting.ts";

const docs = (href: string) => new URL(`../../Trax.Docs/${href.slice("/docs/".length)}.md`, import.meta.url);

test("every answer links to a docs page that exists", () => {
  for (const a of answers) assert.ok(existsSync(docs(a.href)), `${a.question}: ${a.href}`);
});

test("the claims are the docs'", () => {
  const read = (href: string) => readFileSync(docs(href), "utf8");
  assert.match(read("/docs/getting-started"), /The \.NET 10 SDK/);
  assert.match(read("/docs/security/write-a-jwt-principal-resolver"), /Google, Auth0, Entra, Cognito and Okta/);
  assert.match(read("/docs/security/authorization-rules"), /declarations are missing or contradictory does not start/);
  assert.match(read("/docs/reference/feature-files"), /A trigger with no entry is not served/);
  assert.match(read("/docs/effect/metadata"), /`trax\.metadata`/);
  assert.match(read("/docs/reference/versioning"), /released together at one version/);
});
