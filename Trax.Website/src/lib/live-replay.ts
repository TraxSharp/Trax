// Plays back one checkout followed live (src/data/live-recordings.json, written by Trax.Samples/book/ShopfrontRecordings
// in the test runner): what Ada's laptop sent, what her laptop and her phone were pushed, the order's progress, and
// what the hub answered Grace, another signed-in customer, who asked to follow and read Ada's checkout by its id.
//
// The home page plays it a move at a time, as the ChatService demo did: each move is one thing a person did, and it
// plays every event up to the next move at the pace it was recorded.

export interface LiveEvent {
  t: number;
  kind: string;
  screen?: string;
  operation?: string;
  label?: string;
  requestId?: string;
  ms?: number;
  revision?: number | null;
  state?: string | null;
  problem?: unknown;
  sequence?: number;
  step?: string | null;
  stepState?: string | null;
  payload?: unknown;
}

export interface LiveScenario {
  key: string;
  title: string;
  caption: string;
  /** What she put in the cart, as the shop priced it. */
  cart?: { lines: CartLine[]; total: number };
  events: LiveEvent[];
}

export interface SourceFile {
  file: string;
  code: string;
}

export interface LiveRecordings {
  recordedAt: string;
  /** The checkout machine's source. */
  source: SourceFile;
  /** Where each state, event and the invoked order sit in that source, as 1-based line numbers. */
  lines: Record<string, number>;
  train: { name: string; steps: string[]; source: SourceFile };
  scenarios: LiveScenario[];
}

export type Screen = "laptop" | "phone" | "outsider";

export interface Move {
  label: string;
  /** Recording time the move starts at, and the time the next one does (or the end). */
  from: number;
  to: number;
}

export const STATE_LABEL: Record<string, string> = {
  Cart: "In the cart",
  Address: "Address given",
  Payment: "Paying",
  Placing: "Placing the order",
  Placed: "Placed",
  Failed: "Failed",
};

const isOutsider = (e: LiveEvent) => e.screen === "outsider" || e.kind === "outsider";

/** The moves a reader steps through: each request Ada's laptop sent, and Grace's attempt (two requests at once). */
export function movesOf(s: LiveScenario): Move[] {
  const starts: { t: number; label: string }[] = [];
  for (const e of s.events) {
    if (e.kind !== "request") continue;
    if (starts.at(-1)?.t === e.t) continue;
    starts.push({ t: e.t, label: isOutsider(e) ? "Grace, another customer, asks for Ada's checkout" : (e.label ?? "") });
  }
  const end = s.events.at(-1)?.t ?? 0;
  return starts.map((m, i) => ({ label: m.label, from: m.t, to: starts[i + 1]?.t ?? end }));
}

export interface LivePlayback {
  /** How many moves have been started. */
  done: number;
  /** The wall-clock time the latest move started. */
  startedAt: number;
}

/** The recording time on screen: the latest move, played at the recorded pace, never past its end. */
export function timeOf(moves: Move[], p: LivePlayback | null, now: number): number {
  if (!p || p.done === 0) return -1;
  const move = moves[p.done - 1];
  return Math.min(move.to, move.from + Math.max(0, now - p.startedAt));
}

export function busy(moves: Move[], p: LivePlayback | null, now: number): boolean {
  return p != null && p.done > 0 && timeOf(moves, p, now) < moves[p.done - 1].to;
}

/** Everything shown by recording time `at`, in order. The engine's own step events repeat the progress, so they are left out. */
export function playedAt(s: LiveScenario, at: number): (LiveEvent & { id: number })[] {
  return s.events.map((e, id) => ({ ...e, id })).filter((e) => e.t <= at && e.kind !== "junction");
}

export interface CartLine {
  sku: string;
  name: string;
  quantity: number;
  unitPrice: number;
}

/** One of Ada's screens: her checkout as the shop's page shows it, from what that screen was pushed. */
export interface CheckoutPage {
  live: boolean;
  state: string | null;
  revision: number | null;
  /** When the screen was last pushed a change, for the flash that marks it. */
  pushedAt: number | null;
  cart: CartLine[];
  address: string | null;
  payment: string | null;
  /** The order's progress while it is placed, in words. */
  order: string | null;
  /** On the laptop: the button she presses next, and whether its request is out now. */
  action: { label: string; pressed: boolean } | null;
}

/** What Grace's screen shows: each thing Grace asked for, and the answer once it came. */
export interface OutsiderPage {
  asks: { key: string; label: string; answer: string | null }[];
}

const ADDRESS = /^Send it to (.*)$/;

/** Ada's checkout on one of her screens by recording time `at`. A screen shows only what it was pushed. */
export function pageOf(s: LiveScenario, screen: "laptop" | "phone", at: number): CheckoutPage {
  // Which revision each of her requests made, so a pushed revision shows everything sent up to it.
  const made = new Map<string, number>();
  for (const e of s.events) if (e.kind === "answer" && e.requestId && e.revision != null) made.set(e.requestId, e.revision);
  const own = s.events.filter((e) => e.kind === "request" && !isOutsider(e));

  const page: CheckoutPage = { live: false, state: null, revision: null, pushedAt: null, cart: [], address: null, payment: null, order: null, action: null };
  for (const e of s.events) {
    if (e.t > at) break;
    if (e.kind === "push" && e.screen === screen) {
      page.live = true;
      page.state = e.state ?? null;
      page.revision = e.revision ?? null;
      page.pushedAt = e.t;
    }
    if (screen === "laptop" && e.kind === "progress" && e.state) page.order = `Order ${RUN_STATE[e.state] ?? e.state}`;
  }
  for (const r of own) {
    const revision = made.get(r.requestId ?? "");
    if (revision == null || page.revision == null || revision > page.revision) continue;
    if (r.operation === "setLines") page.cart = s.cart?.lines ?? [];
    if (r.operation === "setAddress") page.address = ADDRESS.exec(r.label ?? "")?.[1] ?? r.label ?? null;
    if (r.operation === "choosePayment") page.payment = "Card";
  }
  if (page.state === "Placed") page.order = "Order placed";
  if (screen === "laptop") {
    const answeredAt = new Map(s.events.filter((e) => e.kind === "answer").map((e) => [e.requestId, e.t]));
    // Out once its moment has passed: a move ends at the moment the next request starts, which is not pressed yet.
    const out = own.find((r) => r.t < at && (answeredAt.get(r.requestId) ?? Infinity) > at);
    const upcoming = own.find((r) => r.t >= at);
    const shown = out ?? upcoming;
    page.action = shown ? { label: shown.label ?? "", pressed: shown === out } : null;
  }
  return page;
}

/** What Grace asked for by recording time `at`, each with the hub's answer once it arrived. */
export function outsiderOf(s: LiveScenario, at: number): OutsiderPage {
  const asks: (OutsiderPage["asks"][number] & { operation?: string })[] = [];
  s.events.forEach((e, i) => {
    if (e.t > at || !isOutsider(e)) return;
    if (e.kind === "request") asks.push({ key: String(i), label: e.label ?? "", answer: null, operation: e.operation });
    else {
      const ask = asks.find((x) => x.answer == null && x.operation === e.operation);
      if (ask) ask.answer = answerText(e);
    }
  });
  return { asks: asks.map(({ key, label, answer }) => ({ key, label, answer })) };
}

const RUN_STATE: Record<string, string> = {
  QUEUED: "queued",
  IN_PROGRESS: "running",
  COMPLETED: "done",
  FAILED: "failed",
};

/** The hub's answer to Grace, in words: the problem it sent, or that it sent nothing. */
export function answerText(e: LiveEvent): string {
  const text = JSON.stringify(e.payload ?? null);
  const problem = /"message":"([^"]*)"/.exec(text)?.[1];
  if (problem) return `Refused: "${problem}"`;
  if (/"state":"[A-Z]/.test(text)) return "Sent Ada's checkout";
  return "Nothing: as if the checkout did not exist";
}

/** A step's name as the page shows it. */
export function shownStep(step: string | null | undefined): string {
  if (!step) return "";
  if (step === "(withheld)") return "a step not shown to customers";
  return step.replace(/Junction$/, "");
}

export interface Described {
  title: string;
  note?: string;
  tone: "out" | "in" | "event" | "refused" | "info";
  channel: "http" | "ws";
  who: string;
}

const WHO: Record<string, string> = { laptop: "Ada's laptop", phone: "Ada's phone", outsider: "Grace" };

/** One event as the log under the demo shows it. */
export function describe(e: LiveEvent): Described {
  switch (e.kind) {
    case "request":
      return { title: `${e.operation}`, tone: isOutsider(e) ? "refused" : "out", channel: e.operation === "changed" ? "ws" : "http", who: WHO[e.screen ?? "laptop"] };
    case "answer":
      return { title: `${e.operation} → ${e.state}, revision ${e.revision}`, tone: "in", channel: "http", who: WHO.laptop };
    case "push":
      return { title: `checkoutChanged → ${e.state}, revision ${e.revision}`, tone: "event", channel: "ws", who: WHO[e.screen ?? "laptop"] };
    case "progress":
      return {
        title: e.state ? `order ${RUN_STATE[e.state] ?? e.state}` : `${shownStep(e.step)} ${(e.stepState ?? "").toLowerCase().replace("_", " ")}`,
        tone: "event",
        channel: "ws",
        who: WHO.laptop,
      };
    case "outsider":
      return { title: `${e.operation} → ${answerText(e)}`, tone: "refused", channel: e.operation === "changed" ? "ws" : "http", who: WHO.outsider };
    case "run":
      return { title: `order ${(e.state ?? "").toLowerCase()}`, tone: "info", channel: "ws", who: "the hub" };
    default:
      return { title: e.kind, tone: "info", channel: "http", who: "" };
  }
}

/** The source line an event exercised, as a file name and a 0-based line, or null. */
export function focusOf(data: LiveRecordings, e: LiveEvent): { file: string; line: number } | null {
  const machine = fileName(data.source.file);
  const at = (key: string) => (data.lines[key] != null ? { file: machine, line: data.lines[key] - 1 } : null);
  if (e.kind === "request" && !isOutsider(e)) return at(`event:${e.operation}`);
  if ((e.kind === "push" || e.kind === "answer") && e.state) return at(`state:${e.state}`);
  if (e.kind === "progress" && e.step && e.step !== "(withheld)") {
    const line = data.train.source.code.split("\n").findIndex((l) => l.includes(`<${e.step}>`) || l.includes(`, ${e.step}>`));
    return line >= 0 ? { file: fileName(data.train.source.file), line } : null;
  }
  if (e.kind === "progress" && e.state === "QUEUED") return at("invoke");
  return null;
}

export const fileName = (path: string) => path.split("/").pop() ?? path;
