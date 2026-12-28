// Checks the home page's map (src/lib/one-scenario.ts) against the files it quotes, and its links against the page and
// the docs, so the map cannot drift from the book's shop. Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { existsSync, readdirSync, readFileSync } from "node:fs";
import { feature, roles, scenario } from "../src/lib/one-scenario.ts";

const repo = (path: string) => new URL(`../../${path}`, import.meta.url);
const read = (path: string) => readFileSync(repo(path), "utf8");

test("the scenario is the feature's, line for line", () => {
  const text = read(feature.source);
  for (const line of scenario) assert.ok(text.includes(line.text), `not in ${feature.source}: ${line.text}`);
  for (const line of scenario) if (line.marked) assert.ok(line.text.includes(line.marked), line.text);
});

test("each box's words are in the scenario, inside a marked span", () => {
  for (const role of roles) {
    const at = scenario.filter((line) => line.text.includes(role.from));
    assert.ok(at.length > 0, `${role.id}: "${role.from}" is not in the scenario`);
    assert.ok(
      at.some((line) => line.marked?.includes(role.from)),
      `${role.id}: "${role.from}" is not inside a marked span`,
    );
  }
});

test("every marked span is what some box comes from", () => {
  for (const line of scenario)
    if (line.marked)
      assert.ok(
        roles.some((role) => line.marked!.includes(role.from)),
        `no box comes from "${line.marked}"`,
      );
});

test("what each box shows is drawn from the shop", () => {
  for (const role of roles) {
    assert.ok(existsSync(repo(role.shows.source)), `${role.id}: ${role.shows.source} is gone`);
    const text = read(role.shows.source);
    for (const name of role.shows.names)
      assert.ok(text.includes(name), `${role.id}: "${name}" not in ${role.shows.source}`);
  }
  // A preview that quotes the scenario's message quotes it as the feature has it.
  const said = /Then Ada is told "([^"]+)"/.exec(read(feature.source))![1];
  for (const role of roles)
    for (const p of role.preview) if (p.tone === "refused") assert.equal(p.text, said, role.id);
  const qa = roles.find((r) => r.id === "qa")!;
  assert.ok(read(feature.source).includes(`Scenario: ${qa.preview[0].text.replace(/^✓ /, "")}`));
});

test("every quote is in the file it names", () => {
  for (const role of roles)
    for (const q of role.quotes) {
      assert.ok(existsSync(repo(q.source)), `${role.id}: ${q.source} is gone`);
      const text = read(q.source);
      if (q.names) for (const name of q.names) assert.ok(text.includes(name), `${role.id}: "${name}" not in ${q.source}`);
      else
        for (const line of q.lines.map((l) => l.trim()).filter(Boolean))
          assert.ok(text.includes(line), `${role.id}: "${line}" not in ${q.source}`);
    }
});

test("each column links to a section of the home page or a docs page that exists", () => {
  const landing = new URL("../src/components/landing/", import.meta.url);
  const ids = readdirSync(landing)
    .filter((f) => f.endsWith(".tsx"))
    .flatMap((f) => [...readFileSync(new URL(f, landing), "utf8").matchAll(/\bid="([a-z-]+)"/g)].map((m) => m[1]));
  for (const role of roles) {
    const href = role.more.href;
    if (href.startsWith("#")) assert.ok(ids.includes(href.slice(1)), `${role.id}: no section with id ${href.slice(1)}`);
    else if (href.startsWith("/docs/"))
      assert.ok(existsSync(repo(`Trax.Docs/${href.slice("/docs/".length)}.md`)), `${role.id}: ${href} is not a docs page`);
    else assert.ok(existsSync(repo(`Trax.Website/src/app${href}/page.tsx`)), `${role.id}: ${href} is not a page of the site`);
  }
});

test("every role has its own colour and anchor", () => {
  assert.equal(new Set(roles.map((r) => r.hue)).size, roles.length);
  assert.equal(new Set(roles.map((r) => r.id)).size, roles.length);
});
