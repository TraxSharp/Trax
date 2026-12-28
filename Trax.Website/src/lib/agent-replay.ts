// Plays back the agents demo (src/data/agent-recordings.json): the shop's support agent working Ada's return, recorded
// by Trax.Samples' book/ShopfrontRecordings. Each move holds what was sent and answered, the return as the server held
// it afterwards, what Ada and Bo read in their returns view, and the reads of the return the server had recorded. The
// page steps through it a move at a time; everything it shows is worked out from the recording up to that move, so this
// file holds no state of its own.

import { HUE, NEUTRAL } from "./hue.ts";

export interface Problem {
  code: string;
  message: string;
}

export interface ReturnRow {
  status: string;
  reason: string;
}

export interface RecordedRead {
  reader: string;
  via: string;
}

export interface AgentMove {
  move: number;
  caption: string;
  /** A client's name, or "the shop" for what the server did on its own. */
  by: string;
  operation: string;
  answer: { state: string | null; problem: Problem | null };
  return: { state: string; reason: string };
  views: Record<string, ReturnRow[]>;
  reads: RecordedRead[];
}

export interface AgentRecordings {
  sources: Record<string, { file: string; code: string }>;
  /** The lines of the lexicon that say who may send each operation. */
  rules: Record<string, { source: string; from: number; to: number }>;
  lanes: { key: string; name: string; states: string[]; movers: string | null }[];
  clients: { name: string; role: string; kind: "agent" | "person" }[];
  email: { from: string; orderId: string; why: string };
  moves: AgentMove[];
}

export type Tone = "ok" | "bad" | "info" | "idle";

// One colour per client, in the order the recording lists them: the board, the clients and the panel all use it.
const CLIENT_COLORS = [HUE.blue, HUE.gold, HUE.violet];

export function clientColor(recordings: AgentRecordings, name: string | null | undefined): string {
  const i = recordings.clients.findIndex((c) => c.name === name);
  return i < 0 ? NEUTRAL.lineStrong : CLIENT_COLORS[i % CLIENT_COLORS.length];
}

export interface ReturnView {
  state: string;
  reason: string;
  lane: string;
  /** Who moved it last, or null before anyone has. */
  movedBy: string | null;
  /** Whether this move touched the return. */
  live: boolean;
  /** A move the server refused on this move: who, and which. */
  refused: { by: string; operation: string } | null;
}

export interface ClientView {
  name: string;
  kind: "agent" | "person";
  role: string;
  /** What the client's returns view shows, as of this move. */
  rows: ReturnRow[];
  /** The agent's status lines, one per move it made, oldest first. */
  log: { line: string; tone: Tone }[];
  badge: string | null;
  tone: Tone;
  current: boolean;
}

export interface RuleView {
  allowed: boolean;
  file: string;
  from: number;
  lines: string[];
  message: string;
}

export interface View {
  move: number;
  caption: string;
  ret: ReturnView | null;
  clients: ClientView[];
  reads: RecordedRead[];
  rule: RuleView | null;
}

export function movesOf(recordings: AgentRecordings): number {
  return recordings.moves.length;
}

export function laneOf(recordings: AgentRecordings, state: string): string {
  return recordings.lanes.find((l) => l.states.includes(state))?.key ?? "";
}

/** The agent's status line for one of its moves: the operation, then what came of it. */
export function statusLine(m: AgentMove): string {
  const p = m.answer.problem;
  return p ? `${m.operation} refused ${p.code}: ${p.message}` : `${m.operation} ok, ${m.answer.state ?? m.return.state}`;
}

function toneOf(m: AgentMove): Tone {
  return m.answer.problem ? "bad" : "ok";
}

export function viewAt(recordings: AgentRecordings, move: number): View {
  const played = recordings.moves.filter((m) => m.move <= move);
  const current = played.find((m) => m.move === move) ?? null;
  const last = played.at(-1) ?? null;

  let movedBy: string | null = null;
  for (const m of played) if (!m.answer.problem) movedBy = m.by;
  const ret: ReturnView | null = last
    ? {
        state: last.return.state,
        reason: last.return.reason,
        lane: laneOf(recordings, last.return.state),
        movedBy,
        live: current !== null,
        refused: current?.answer.problem ? { by: current.by, operation: current.operation } : null,
      }
    : null;

  const clients = recordings.clients.map((c): ClientView => {
    const own = played.filter((m) => m.by === c.name);
    const mine = own.at(-1);
    return {
      name: c.name,
      kind: c.kind,
      role: c.role,
      rows: last?.views[c.name] ?? [],
      log: own.map((m) => ({ line: statusLine(m), tone: toneOf(m) })),
      badge: mine ? (mine.answer.problem ? "refused" : "allowed") : null,
      tone: mine ? toneOf(mine) : "idle",
      current: current?.by === c.name,
    };
  });

  return {
    move,
    caption: current?.caption ?? "",
    ret,
    clients,
    reads: last?.reads ?? [],
    rule: current ? ruleOf(recordings, current) : null,
  };
}

// The lexicon's lines for the move's operation, with what the server answered. Moves the lexicon says nothing about
// (Ada starting her own return, the shop's check) show none.
function ruleOf(recordings: AgentRecordings, m: AgentMove): RuleView | null {
  const span = recordings.rules[m.operation];
  const source = span ? recordings.sources[span.source] : undefined;
  if (!span || !source) return null;
  const p = m.answer.problem;
  return {
    allowed: !p,
    file: source.file,
    from: span.from,
    lines: source.code.split("\n").slice(span.from - 1, span.to),
    message: p ? `${p.code}: ${p.message}` : `${m.operation} ok: the return is ${m.answer.state ?? m.return.state}`,
  };
}
