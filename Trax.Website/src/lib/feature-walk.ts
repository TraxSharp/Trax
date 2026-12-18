// The home page's features demo: the online shop's returns feature (Trax.Samples/book/Shopfront), walked a step at a
// time on the return machine Trax derived from it. src/data/feature-walk.json holds verbatim copies of the feature,
// the lexicon and what `trax machine from-gherkin` wrote; tests/feature-walk.test.ts checks every line, phrase and
// part this file names against them, and the copies against the sample.
//
// Each step colours one phrase of its line by what it becomes, and lights the part of the machine it produced in the
// same colour. What a step means follows Trax.Docs/reference/feature-files.md, "The steps" and "How a scenario is read".

import { HUE } from "./hue.ts";

export type Kind = "who" | "command" | "guard" | "state" | "work" | "view";

export const KINDS: Record<Kind, { label: string; color: string }> = {
  who: { label: "who may do it", color: HUE.blue },
  command: { label: "a move", color: HUE.amber },
  guard: { label: "a check, and what it says when it fails", color: HUE.violet },
  state: { label: "a state", color: HUE.green },
  work: { label: "the order check, the code a developer writes", color: HUE.pink },
  view: { label: "what Ada's screen shows", color: HUE.teal },
};

/** A part of the diagram, a line of access.txt, or the screen, that a step can light. */
export type Part =
  | `state:${string}`
  | "edge:Describe"
  | "edge:Send"
  | "guard:Send"
  | "edge:accepted"
  | "edge:refused"
  | "edge:unchecked"
  | "work:Checking"
  | `access:${string}`
  | "view:returns";

export type Derived =
  | { from: "access"; lines: string[] }
  | { from: "ir"; pick: `from:${string}` | `transition:${string}` | `outcome:${string}` }
  | { from: "glossary"; pick: `invokes:${string}` | `view:${string}` };

/** A phrase of one line of the feature, and what it becomes. */
export interface Mark {
  line: number;
  phrase: string;
  kind: Kind;
}

/** What the customer's app shows: her return's state, what she filled in, what the server told her. */
export interface Customer {
  state: string | null;
  orderId: string;
  reason: string;
  told: string | null;
}

export interface WalkStep {
  /** The phrases this moment acts out, the first one's kind the moment's colour. */
  marks: Mark[];
  /** Who acts: Ada, or the server. */
  actor: "Ada" | "server";
  lit: Part[];
  ada: Customer;
  says: string;
  derived: Derived;
}

/** The colour a moment is shown in: its first phrase's. */
export const kindOf = (s: WalkStep): Kind => s.marks[0].kind;

const c = (state: string | null, filled = false, told: string | null = null): Customer => ({
  state,
  orderId: filled ? ORDER : "",
  reason: filled ? REASON : "",
  told,
});
const ORDER = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";
const REASON = "It arrived broken";
const TOLD = "Say why you are sending it back.";

// One story through the feature: each moment is a line or a few of a scenario, in an order the machine allows. Ada
// sends her return before saying why and is refused, fills it in, sends it again, and the shop checks the order and
// accepts it. The scenarios where the shop refuses or cannot check are in the feature but not in the story, since Ada's
// return is accepted; the diagram still draws where they go.
export const WALK: WalkStep[] = [
  {
    marks: [{ line: 6, phrase: "is a customer", kind: "who" }],
    actor: "server",
    lit: ["access:@customer: roles Customer"],
    ada: c(null),
    says: "Ada signs in. Anyone with the Customer role is a customer.",
    derived: { from: "access", lines: ["@customer: roles Customer"] },
  },
  {
    marks: [{ line: 7, phrase: "has a return", kind: "command" }],
    actor: "Ada",
    lit: ["access:order-return start: customer", "state:Draft"],
    ada: c("Draft"),
    says: "She starts a return of her own. A new return is a draft, and only a customer may start one.",
    derived: { from: "access", lines: ["order-return start: customer"] },
  },
  {
    marks: [
      { line: 21, phrase: "has no reason", kind: "guard" },
      { line: 22, phrase: "sends her return", kind: "command" },
      { line: 23, phrase: "“Say why you are sending it back.”", kind: "guard" },
      { line: 24, phrase: "is still a draft", kind: "state" },
    ],
    actor: "Ada",
    lit: ["guard:Send", "edge:Send", "access:order-return Send: customer, support", "state:Draft"],
    ada: c("Draft", false, TOLD),
    says: "She sends it before saying why. Sending needs a reason, so the server refuses with the scenario's message and the return stays a draft.",
    derived: { from: "ir", pick: "transition:Send" },
  },
  {
    marks: [
      { line: 10, phrase: "fills in her return", kind: "command" },
      { line: 11, phrase: "is a draft", kind: "state" },
    ],
    actor: "Ada",
    lit: ["edge:Describe", "access:order-return Describe: customer, support", "state:Draft"],
    ada: c("Draft", true),
    says: "She fills in which order and why. The return stays a draft and keeps both.",
    derived: { from: "ir", pick: "transition:Describe" },
  },
  {
    marks: [{ line: 12, phrase: `show reason "${REASON}"`, kind: "view" }],
    actor: "Ada",
    lit: ["view:returns"],
    ada: c("Draft", true),
    says: "Her returns screen shows the reason she gave.",
    derived: { from: "glossary", pick: "view:reason" },
  },
  {
    marks: [
      { line: 15, phrase: "has a reason", kind: "guard" },
      { line: 16, phrase: "sends her return", kind: "command" },
      { line: 17, phrase: "is being checked", kind: "state" },
    ],
    actor: "Ada",
    lit: ["guard:Send", "edge:Send", "state:Checking", "work:Checking"],
    ada: c("Checking", true),
    says: "Now the check passes and the return is being checked. While it is, the server runs the order check, the one piece of code a developer writes here: is this order Ada's?",
    derived: { from: "glossary", pick: "invokes:Checking" },
  },
  {
    marks: [{ line: 18, phrase: 'show status "Being checked"', kind: "view" }],
    actor: "Ada",
    lit: ["view:returns"],
    ada: c("Checking", true),
    says: "Her screen shows the state with the label the glossary gives it.",
    derived: { from: "glossary", pick: "view:status" },
  },
  {
    marks: [
      { line: 33, phrase: "the return is accepted", kind: "work" },
      { line: 34, phrase: "is accepted", kind: "state" },
    ],
    actor: "server",
    lit: ["work:Checking", "edge:accepted", "state:Accepted"],
    ada: c("Accepted", true),
    says: "The order is hers, so the check answers yes and the return is accepted. A no would refuse it, and a check that fails or is called off leaves it not checked.",
    derived: { from: "ir", pick: "outcome:Checking.done" },
  },
  {
    marks: [{ line: 35, phrase: 'show status "Accepted"', kind: "view" }],
    actor: "Ada",
    lit: ["view:returns"],
    ada: c("Accepted", true),
    says: "Ada's screen shows the return accepted.",
    derived: { from: "glossary", pick: "view:status" },
  },
];

export interface Ir {
  id: string;
  initialState: string;
  initialContext?: Record<string, unknown>;
  states: string[];
  transitions: { from: string; to: string; trigger: string; guard?: unknown; guardMessage?: string; reduce?: unknown }[];
  outcomes?: Record<string, { state: string; outcome: string; edges: { to: string; guard?: unknown; reduce?: unknown }[] }>;
}

export interface GlossaryMachine {
  states: Record<string, string | { phrase: string }>;
  triggers: Record<string, { phrase: string; reduce?: unknown }>;
  guards?: Record<string, { holds: string; fails: string; rule: unknown }>;
  invokes?: Record<
    string,
    { train: string; input: Record<string, string>; output?: unknown; outcomes?: Record<string, unknown>; examples?: Record<string, Record<string, unknown>> }
  >;
  start?: string;
  initial: string;
  ownedBy?: string;
  noun?: string;
}

export interface WalkData {
  sample: string;
  feature: { file: string; text: string };
  lexicon: { file: string; text: string };
  access: { file: string; text: string };
  machine: { file: string; ir: Ir };
  host: {
    file: string;
    host: { machines: Record<string, { invokes?: Record<string, { input: Record<string, string>; train: string }> }> };
  };
  glossary: {
    file: string;
    glossary: {
      actors: Record<string, { noun: string; roles: string[] }>;
      machines: Record<"order-return", GlossaryMachine>;
      views: Record<string, { reads: unknown; fields: Record<string, { from: string; labels?: Record<string, string> }> }>;
    };
  };
}

/** The feature's own spelling of a phrase. */
export function inFeature(phrase: string): string {
  return phrase.replace(/[“”]/g, '"');
}

/** The derived text a step is read from: the file it is in and the lines to show. */
export function derivedOf(data: WalkData, d: Derived): { file: string; text: string } {
  if (d.from === "access") return { file: data.access.file, text: d.lines.join("\n") };
  if (d.from === "ir") {
    const { file, ir } = data.machine;
    if (d.pick.startsWith("from:")) {
      const from = d.pick.slice("from:".length);
      const moves = ir.transitions.filter((x) => x.from === from).map((x) => `${x.trigger} → ${x.to}`);
      return { file, text: `moves from ${from}:\n${moves.map((m) => `  ${m}`).join("\n")}` };
    }
    if (d.pick.startsWith("transition:")) {
      const t = ir.transitions.find((x) => x.trigger === d.pick.slice("transition:".length));
      return { file, text: t ? json(t) : "" };
    }
    const o = ir.outcomes?.[d.pick.slice("outcome:".length)];
    return { file, text: o ? json({ state: o.state, outcome: o.outcome, edges: o.edges }) : "" };
  }
  const file = data.glossary.file;
  const [kind, name] = d.pick.split(":");
  if (kind === "invokes") {
    // What the check is given and the answers the feature names. The code it runs is listed under the demo.
    const inv = data.glossary.glossary.machines["order-return"].invokes?.[name];
    return { file, text: inv ? json({ input: inv.input, output: inv.output, outcomes: inv.outcomes }) : "" };
  }
  const field = data.glossary.glossary.views.returns?.fields[name];
  return { file, text: field ? json({ [name]: field }) : "" };
}

// Short JSON: one key per line at the top, objects inline.
function json(value: Record<string, unknown>): string {
  const inner = Object.entries(value).map(([k, v]) => `  ${JSON.stringify(k)}: ${JSON.stringify(v)}`);
  return `{\n${inner.join(",\n")}\n}`;
}

/** Every line of access.txt, in the file's order. */
export function accessLines(data: WalkData): string[] {
  return data.access.text.split("\n").filter((l) => l.trim() !== "");
}

type Line = { n: number; text: string };

/**
 * The feature's lines to show, as cards in the file's order: the Feature line with the Background, then every
 * scenario a moment acts out. Each card holds a run of the file's own lines, numbered as in the file. Comments and tags
 * above a scenario are left out (they are notes on how the tests run, not behaviour), as are the scenarios the story
 * does not use.
 */
export function featureBlocks(data: WalkData): Line[][] {
  const used = new Set(WALK.flatMap((w) => w.marks.map((m) => m.line)));
  // Blocks are separated by blank lines: the feature's header, the Background, then one per scenario.
  const blocks: Line[][] = [[]];
  data.feature.text.split("\n").forEach((text, i) => {
    if (text.trim() === "") {
      if (blocks[blocks.length - 1].length) blocks.push([]);
      return;
    }
    if (/^\s*[#@]/.test(text)) return;
    blocks[blocks.length - 1].push({ n: i + 1, text });
  });
  const [title, background, ...scenarios] = blocks.filter((b) => b.length);
  // The header and the Background are one card, with the blank line between them, so its numbers run on.
  const gap = { n: background[0].n - 1, text: "" };
  return [[...title, gap, ...background], ...scenarios.filter((b) => b.some((l) => used.has(l.n)))];
}

/** Every line featureBlocks shows, in order. */
export function featureLines(data: WalkData): Line[] {
  return featureBlocks(data).flat();
}

/** How many scenarios the feature has. */
export function scenarioCount(data: WalkData): number {
  return data.feature.text.split("\n").filter((l) => /^\s*Scenario:/.test(l)).length;
}
