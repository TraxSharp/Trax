// The home page speaks of workflows and steps, not trains and junctions: the words a reader meets first are the
// plain ones, and the docs introduce Trax's own. Only what a visitor can read is checked: the text between JSX tags
// and the string literals of src/components/landing/ that hold a space (a sentence, a label, a caption). Code, comments,
// className values and strings without a space (an identifier, a type name, a path) keep Trax's names.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import ts from "typescript";

const landing = join(import.meta.dirname, "..", "src", "components", "landing");
const refused = /\b(train|junction|track)s?\b/i;

// The visible text of one component, with the line each piece starts on.
function visibleText(file: string, source: string): { line: number; text: string }[] {
  const tree = ts.createSourceFile(file, source, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);
  const found: { line: number; text: string }[] = [];
  // A piece's line is the line of its first word: JSX text starts right after the tag, often a line above.
  const add = (node: ts.Node, text: string) => {
    const at = node.getStart(tree) + (ts.isJsxText(node) ? text.length - text.trimStart().length : 0);
    found.push({ line: tree.getLineAndCharacterOfPosition(at).line + 1, text });
  };
  const visit = (node: ts.Node) => {
    if (ts.isJsxText(node)) {
      if (node.text.trim()) add(node, node.text);
    } else if (
      ts.isStringLiteral(node) ||
      ts.isNoSubstitutionTemplateLiteral(node) ||
      ts.isTemplateHead(node) ||
      ts.isTemplateMiddle(node) ||
      ts.isTemplateTail(node)
    ) {
      const inImport = ts.isImportDeclaration(node.parent) || ts.isExportDeclaration(node.parent);
      const inClassName =
        ts.isJsxAttribute(node.parent) && node.parent.name.getText(tree) === "className";
      if (!inImport && !inClassName && /\s/.test(node.text)) add(node, node.text);
    }
    ts.forEachChild(node, visit);
  };
  visit(tree);
  return found;
}

function offenders(): string[] {
  const out: string[] = [];
  for (const name of readdirSync(landing).filter((n) => /\.tsx?$/.test(n)).sort()) {
    const file = join(landing, name);
    for (const { line, text } of visibleText(file, readFileSync(file, "utf8")))
      if (refused.test(text)) out.push(`src/components/landing/${name}:${line}: ${text.trim()}`);
  }
  return out;
}

test("the landing components' visible text says workflow and step, not train, junction or track", () => {
  const found = offenders();
  assert.deepEqual(found, [], `say "workflow" and "step" on the home page:\n${found.join("\n")}`);
});

test("the check reads JSX text and sentences, and leaves code and identifiers alone", () => {
  const sample = [
    'import { x } from "@/lib/train stuff";',
    "// the train in a comment",
    "const kind = \"train\";",
    'const label = "starts the train";',
    "export const A = () => (",
    '  <p className="uppercase tracking-wider">',
    "    watch the junction run",
    "  </p>",
    ");",
  ].join("\n");
  const flagged = visibleText("Sample.tsx", sample).filter(({ text }) => refused.test(text));
  assert.deepEqual(
    flagged.map(({ line, text }) => [line, text.trim()]),
    [
      [4, "starts the train"],
      [7, "watch the junction run"],
    ],
  );
});
