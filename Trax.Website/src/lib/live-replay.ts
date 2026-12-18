// Plays back one checkout followed live (src/data/live-recordings.json, written by Trax.Samples/book/ShopfrontRecordings
// in the test runner): what Ada's laptop sent, what her laptop and her phone were pushed, the order's progress, and
// what the hub answered Bo, another signed-in customer, who asked to follow and read her checkout by its id.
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

/** The moves a reader steps through: each request Ada's laptop sent, and Bo's attempt (two requests at once). */
export function movesOf(s: LiveScenario): Move[] {
  const starts: { t: number; label: string }[] = [];
  for (const e of s.events) {
    if (e.kind !== "request") continue;
    if (starts.at(-1)?.t === e.t) continue;
    starts.push({ t: e.t, label: isOutsider(e) ? "Bo, another customer, asks for her checkout" : (e.label ?? "") });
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

export interface ViewLine {
  key: string;
  kind: "mine" | "pushed" | "system" | "refused";
  text: string;
}

/** What one screen shows by recording time `at`. */
export function viewOf(s: LiveScenario, screen: Screen, at: number): { live: boolean; lines: ViewLine[] } {
  const lines: ViewLine[] = [];
  let live = false;
  s.events.forEach((e, i) => {
    if (e.t > at) return;
    const key = String(i);
    if (screen === "outsider") {
      if (!isOutsider(e)) return;
      if (e.kind === "request") lines.push({ key, kind: "mine", text: e.label ?? "" });
      else lines.push({ key, kind: "refused", text: answerText(e) });
      return;
    }
    if (screen === "laptop" && e.kind === "request" && !isOutsider(e)) lines.push({ key, kind: "mine", text: e.label ?? "" });
    if (e.kind === "push" && e.screen === screen) {
      live = true;
      lines.push({ key, kind: "pushed", text: `${STATE_LABEL[e.state ?? ""] ?? e.state ?? ""} (revision ${e.revision})` });
    }
    if (screen === "laptop" && e.kind === "progress" && e.state) lines.push({ key, kind: "system", text: `Order ${RUN_STATE[e.state] ?? e.state}` });
  });
  return { live, lines };
}

const RUN_STATE: Record<string, string> = {
  QUEUED: "queued",
  IN_PROGRESS: "running",
  COMPLETED: "done",
  FAILED: "failed",
};

/** The hub's answer to Bo, in words: the problem it sent, or that it sent nothing. */
export function answerText(e: LiveEvent): string {
  const text = JSON.stringify(e.payload ?? null);
  const problem = /"message":"([^"]*)"/.exec(text)?.[1];
  if (problem) return `Refused: "${problem}"`;
  if (/"state":"[A-Z]/.test(text)) return "Sent her checkout";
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

const WHO: Record<string, string> = { laptop: "Ada's laptop", phone: "Ada's phone", outsider: "Bo" };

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
