"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import CodeFold from "./CodeFold";
import PhoneFrame from "./PhoneFrame";
import ReplayToolbar, { PrimaryButton, ToolButton } from "./ReplayToolbar";
import { clientColor, movesOf, viewAt, type AgentRecordings, type ClientView, type RecordedRead, type ReturnView, type RuleView, type Tone } from "@/lib/agent-replay";
import { HUE, NEUTRAL, alpha } from "@/lib/hue";

// The shop's support agent, replayed a move at a time: the return the server holds, what each caller sees, and the
// rule behind each move. It plays itself once the first time it is on screen; Back and Next take over.
const TONE: Record<Tone, string> = { ok: HUE.green, bad: HUE.redSoft, info: HUE.blue, idle: NEUTRAL.muted };
const PACE_MS = 2600;
// The rule panel's fixed height, in pixels: room for a trigger's lines and the server's answer.
const RULE_HEIGHT = 150;
// A lane's fixed height, in pixels: its heading, the one card and room around it, so no lane grows.
const LANE_HEIGHT = 236;
const CARD_HEIGHT = 160;

export default function AgentReplay({ recordings }: { recordings: AgentRecordings }) {
  const [move, setMove] = useState(0);
  const [playing, setPlaying] = useState(false);
  const last = movesOf(recordings);
  const view = useMemo(() => viewAt(recordings, move), [recordings, move]);

  const running = playing && move < last;
  useEffect(() => {
    if (!running) return;
    const timer = setTimeout(() => setMove((m) => m + 1), move === 0 ? 900 : PACE_MS);
    return () => clearTimeout(timer);
  }, [running, move]);

  // Play once, the first time the demo is on screen and the tab is in front, unless the reader prefers less motion.
  const root = useRef<HTMLDivElement>(null);
  const autoplayed = useRef(false);
  useEffect(() => {
    const node = root.current;
    if (!node || typeof IntersectionObserver === "undefined") return;
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    let seen = false;
    const start = () => {
      if (!seen || autoplayed.current || document.visibilityState !== "visible") return;
      autoplayed.current = true;
      setPlaying(true);
    };
    const observer = new IntersectionObserver(
      ([entry]) => {
        seen = entry.intersectionRatio >= 0.35;
        start();
      },
      { threshold: [0, 0.35] },
    );
    observer.observe(node);
    document.addEventListener("visibilitychange", start);
    return () => {
      observer.disconnect();
      document.removeEventListener("visibilitychange", start);
    };
  }, []);

  const step = (to: number) => {
    autoplayed.current = true;
    setPlaying(false);
    setMove(Math.max(0, Math.min(last, to)));
  };

  const email = recordings.email;
  const opening = `${email.from} writes to support about order ${email.orderId.slice(0, 8)}: "${email.why}". Sam, the support agent, may move a return only as the shop's rules let it.`;

  return (
    <div ref={root} className="flex flex-col gap-4">
      {/* The return across the whole width, as the server holds it, with what the server recorded; then each caller's
          view in one row; then the rule behind the move, folded. */}
      <div className="flex flex-col gap-2 rounded-[10px] border border-accent-muted bg-bg-secondary p-2.5">
        <div className="flex items-baseline gap-2.5 px-0.5">
          <span className="text-xs font-semibold uppercase tracking-wider text-accent-bright">Trax server</span>
          <span className="text-xs text-text-muted">Ada&apos;s return, which only the server moves</span>
        </div>
        <div className="grid gap-2 [grid-template-columns:repeat(auto-fit,minmax(150px,1fr))]">
          {recordings.lanes.map((lane) => (
            <div key={lane.key} style={{ height: LANE_HEIGHT }} className="flex min-w-0 flex-col gap-2 overflow-hidden rounded-lg border border-border bg-bg-secondary p-2.5">
              <div className="flex items-baseline justify-between gap-1.5">
                <span className="text-xs font-semibold uppercase tracking-wide text-text-secondary">{lane.name}</span>
                <span className="font-mono text-[11px] text-text-muted">{view.ret?.lane === lane.key ? 1 : 0}</span>
              </div>
              <div className="flex min-h-4 items-center gap-1.5 text-[11px] text-text-secondary">
                <Dot color={lane.movers ? NEUTRAL.muted : NEUTRAL.lineStrong} />
                <span className="truncate">{lane.movers ? `moved on by ${lane.movers}` : "no one moves it on"}</span>
              </div>
              {view.ret?.lane === lane.key && <ReturnCard ret={view.ret} color={clientColor(recordings, view.ret.movedBy)} />}
            </div>
          ))}
        </div>
        <div className="flex min-h-[44px] flex-wrap items-center gap-x-3 gap-y-1 rounded-lg border border-border bg-bg-secondary px-3 py-2 font-mono text-[11px]">
          <span className="font-sans text-xs font-semibold uppercase tracking-wide text-text-secondary">Recorded</span>
          {view.reads.length === 0 ? (
            <span className="text-text-muted">no one but Ada has read her return</span>
          ) : (
            readsShown(view.reads).map((r) => (
              <span key={r.key} className="flex items-center gap-1.5" style={{ color: r.via.startsWith("refused:") ? TONE.bad : undefined }}>
                <Dot color={clientColor(recordings, r.reader)} />
                {r.reader} {r.via}
                {r.times > 1 ? ` ×${r.times}` : ""}
              </span>
            ))
          )}
        </div>
      </div>

      <div className="grid min-w-0 content-start gap-4 [grid-template-columns:repeat(auto-fit,minmax(264px,1fr))]">
        {view.clients.map((c) =>
          c.kind === "agent" ? (
            <AgentPanel key={c.name} client={c} color={clientColor(recordings, c.name)} email={email} />
          ) : (
            <Phone key={c.name} client={c} color={clientColor(recordings, c.name)} />
          ),
        )}
      </div>

      {/* Under the board and the screens it drives. The caption is as tall as the longest the recording gives (two lines
          at full width), so the buttons under it never move as captions change length. */}
      <ReplayToolbar caption={move === 0 ? opening : view.caption} reserve="min-h-[7.5em] md:min-h-[4.5em] lg:min-h-[3em]">
        <ToolButton onClick={() => step(move - 1)}>Back</ToolButton>
        <PrimaryButton onClick={() => step(move + 1)}>Next move</PrimaryButton>
        <ToolButton onClick={() => step(0)}>Start over</ToolButton>
        <span className="font-mono text-xs text-text-muted">
          move {move} / {last}
        </span>
      </ReplayToolbar>

      <CodeFold label="The rule behind each move" pulse={view.rule ? move : null} color={view.rule ? (view.rule.allowed ? TONE.ok : TONE.bad) : undefined}>
        <RulePanel rule={view.rule} />
      </CodeFold>
    </div>
  );
}

// The server's record, folded so it fits one line: each move of the agent's in order, and each other way someone read
// the return once, with how many times (Bo's screen reads it through the returns view on every move).
function readsShown(reads: RecordedRead[]): { key: string; reader: string; via: string; times: number }[] {
  const shown: { key: string; reader: string; via: string; times: number }[] = [];
  reads.forEach((r, i) => {
    const repeat = r.via.startsWith("move:") || r.via.startsWith("refused:") ? undefined : shown.find((s) => s.reader === r.reader && s.via === r.via);
    if (repeat) repeat.times += 1;
    else shown.push({ key: `${i}`, reader: r.reader, via: r.via, times: 1 });
  });
  return shown;
}

function Dot({ color }: { color: string }) {
  return <span className="inline-block size-2 flex-none rounded-full" style={{ background: color }} />;
}

function ReturnCard({ ret, color }: { ret: ReturnView; color: string }) {
  const wrong = ret.refused ? TONE.bad : null;
  const chip = ret.lane === "decided" ? HUE.greenDeep : ret.live ? HUE.green : NEUTRAL.muted;
  return (
    <div
      style={{ height: CARD_HEIGHT, ...(wrong ? { borderColor: wrong, boxShadow: `0 0 0 3px ${alpha(wrong, 20)}` } : {}) }}
      className={`flex flex-none flex-col gap-1.5 overflow-hidden rounded-md border bg-bg-primary px-2.5 py-2 transition-colors ${
        ret.live && !wrong ? "border-accent shadow-[0_0_0_3px_color-mix(in_srgb,var(--accent)_15%,transparent)]" : "border-border"
      }`}
    >
      <div className="flex flex-none flex-nowrap items-center justify-between gap-1 font-mono text-[10.5px] text-text-muted">
        <span className="flex-none">Ada&apos;s return</span>
        <span className="min-w-0 truncate rounded px-1" title={ret.state} style={{ border: `1px solid ${alpha(chip, 33)}`, color: chip }}>
          {ret.state}
        </span>
      </div>
      <div title={ret.reason} className="h-[53px] flex-none line-clamp-3 text-[12.5px] leading-[1.4] text-text-primary">
        {ret.reason ? `"${ret.reason}"` : <span className="text-text-muted">no reason yet</span>}
      </div>
      {wrong && ret.refused ? (
        <div className="mt-auto flex h-[15px] flex-none items-center gap-1.5 text-[10.5px] font-medium" style={{ color: wrong }}>
          <Dot color={wrong} />
          <span className="truncate">
            refused: {ret.refused.by} {ret.refused.operation}
          </span>
        </div>
      ) : (
        <div className="mt-auto flex h-[15px] flex-none items-center gap-1.5 text-[10.5px] text-text-muted">
          <Dot color={ret.movedBy ? color : NEUTRAL.lineStrong} />
          <span className="truncate">{ret.movedBy ? `last moved by ${ret.movedBy}` : "not started"}</span>
        </div>
      )}
    </div>
  );
}

// Ada's and Bo's phones: the shop's returns view as each one reads it.
function Phone({ client, color }: { client: ClientView; color: string }) {
  const staff = client.role === "Staff";
  return (
    <div className="flex min-w-0 flex-col items-center">
      <PhoneFrame ring={client.current ? color : null}>
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-bg-primary">
          <div className="border-b border-border px-4 pb-3 pt-4">
            <p className="text-[11px] font-semibold uppercase tracking-wider text-text-muted">{staff ? "Returns" : "Your returns"}</p>
            <p className="text-xs text-text-secondary">The shop · signed in as {client.name}</p>
          </div>
          <div className="flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto px-4 py-3 text-xs">
            {client.rows.length === 0 && <p className="text-text-muted">No returns yet</p>}
            {client.rows.map((row, i) => (
              <div key={i} className="rounded-md border border-border px-3 py-2">
                <p className="text-text-muted">{staff ? "Ada's return" : "Your mug"}</p>
                <p className="mt-1 text-lg font-semibold text-text-primary">{row.status}</p>
                <p className="mt-1 text-text-secondary">{row.reason || "No reason given yet"}</p>
              </div>
            ))}
          </div>
        </div>
      </PhoneFrame>
      <p className="mt-2 text-center text-xs text-text-muted">
        {client.name}, {staff ? "staff" : "the customer"}
      </p>
    </div>
  );
}

// Sam: an agent, not a person, so a process and its status lines rather than a phone, as tall as the phones beside it.
function AgentPanel({ client, color, email }: { client: ClientView; color: string; email: AgentRecordings["email"] }) {
  const tone = TONE[client.tone];
  const ring = client.current ? (client.tone === "bad" ? tone : color) : null;
  return (
    <div className="flex min-w-0 flex-col items-center">
      <div
        className="mx-auto flex h-[440px] w-[264px] max-w-full flex-none flex-col gap-2 overflow-hidden rounded-xl border border-border bg-bg-secondary px-3 py-2.5 transition-colors"
        style={{ borderColor: ring ?? undefined, boxShadow: ring ? `0 0 0 3px ${alpha(ring, 15)}` : undefined }}
      >
        <div className="flex min-w-0 flex-nowrap items-center gap-2">
          <Dot color={color} />
          <span className="flex-none text-[13px] font-semibold text-text-primary">{client.name}</span>
          <span className="min-w-0 flex-auto truncate font-mono text-[11px] text-text-muted">role {client.role}</span>
          <span
            className="ml-auto flex-none rounded-full px-2 py-px text-[11px]"
            style={{ border: `1px solid ${alpha(client.badge ? tone : NEUTRAL.lineStrong, 40)}`, color: client.badge ? tone : NEUTRAL.muted }}
          >
            {client.badge ?? "idle"}
          </span>
        </div>
        <div className="rounded-md border border-border bg-bg-primary px-2.5 py-2 font-mono text-[11px] leading-normal text-text-secondary">
          <p className="text-text-muted">email from {email.from}</p>
          <p>order {email.orderId.slice(0, 8)}</p>
          <p className="text-text-primary">&quot;{email.why}&quot;</p>
        </div>
        <div className="flex min-h-0 flex-1 flex-col gap-1.5 overflow-y-auto font-mono text-[11.5px] leading-normal [overflow-wrap:anywhere]">
          {client.log.length === 0 && <span className="text-text-muted">waiting</span>}
          {client.log.map((l, i) => (
            <span key={i} style={{ color: TONE[l.tone] }}>
              {l.line}
            </span>
          ))}
        </div>
      </div>
      <p className="mt-2 text-center text-xs text-text-muted">{client.name}, the support agent</p>
    </div>
  );
}

// The lexicon's lines for the current move's operation, with what the server answered. It keeps its height on moves
// with nothing to show, so the page below never moves.
function RulePanel({ rule }: { rule: RuleView | null }) {
  const tone = rule ? (rule.allowed ? TONE.ok : TONE.bad) : NEUTRAL.lineStrong;
  return (
    <div
      style={{ height: RULE_HEIGHT, borderColor: rule ? alpha(tone, 53) : undefined }}
      className="flex flex-col gap-1.5 overflow-hidden rounded-lg border border-border bg-bg-secondary px-3 py-2.5"
    >
      {rule ? (
        <>
          <div className="flex min-w-0 items-baseline gap-2 text-xs">
            <span className="flex-none font-semibold uppercase tracking-wide" style={{ color: tone }}>
              {rule.allowed ? "Allowed by" : "Refused by"}
            </span>
            <span className="min-w-0 truncate font-mono text-text-muted">
              {rule.file}:{rule.from}
            </span>
          </div>
          <pre className="min-h-0 flex-auto overflow-x-auto font-mono text-[11.5px] leading-[1.55] text-text-secondary">
            {dedent(rule.lines).map((line, i) => (
              <div key={i} className="flex gap-3">
                <span className="w-7 flex-none select-none text-right text-text-muted">{rule.from + i}</span>
                <span className="whitespace-pre">{line}</span>
              </div>
            ))}
          </pre>
          <div title={rule.message} className="line-clamp-2 flex-none border-t border-border pt-1.5 font-mono text-[11.5px] leading-normal [overflow-wrap:anywhere]" style={{ color: tone }}>
            {rule.message}
          </div>
        </>
      ) : (
        <div className="flex h-full items-center justify-center text-xs text-text-muted">No rule of the agent&apos;s on this move.</div>
      )}
    </div>
  );
}

function dedent(lines: string[]): string[] {
  const indent = Math.min(...lines.filter((l) => l.trim()).map((l) => l.length - l.trimStart().length));
  return lines.map((l) => l.slice(Number.isFinite(indent) ? indent : 0));
}
