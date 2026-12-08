// Every npm install CI, the release and Vercel run skips the packages' install scripts, so a dependency's postinstall
// never runs with the job's token or the deploy's environment. Lines that are YAML comments are prose, not commands.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync, statSync } from "node:fs";
import { join, relative } from "node:path";

const root = join(import.meta.dirname, "..", "..");
const install = /\bnpm\s+(ci|install|i)\b/;

function yamlFiles(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return yamlFiles(path);
    return /\.ya?ml$/.test(name) ? [path] : [];
  });
}

function installs(): { where: string; line: string }[] {
  const found: { where: string; line: string }[] = [];
  for (const file of [...yamlFiles(join(root, ".github", "workflows")), ...yamlFiles(join(root, ".github", "actions"))])
    readFileSync(file, "utf8")
      .split("\n")
      .forEach((line, i) => {
        if (!line.trimStart().startsWith("#") && install.test(line))
          found.push({ where: `${relative(root, file)}:${i + 1}`, line: line.trim() });
      });
  const vercel = JSON.parse(readFileSync(join(import.meta.dirname, "..", "vercel.json"), "utf8"));
  found.push({ where: "Trax.Website/vercel.json installCommand", line: String(vercel.installCommand ?? "") });
  return found;
}

test("every npm install in the workflows, actions and vercel.json passes --ignore-scripts", () => {
  const all = installs();
  assert.ok(all.length > 10, `found only ${all.length} npm installs: the files moved, or this test reads the wrong place`);
  const without = all.filter(({ line }) => !line.includes("--ignore-scripts"));
  assert.deepEqual(
    without.map(({ where, line }) => `${where}: ${line}`),
    [],
    "add --ignore-scripts to each",
  );
});
