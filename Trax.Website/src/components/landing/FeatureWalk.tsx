"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import CodeFold from "./CodeFold";
import PhoneFrame from "./PhoneFrame";
import ReplayToolbar, { PrimaryButton, ToolButton } from "./ReplayToolbar";
import StepButtons from "./StepButtons";
import data from "@/data/feature-walk.json";
import { KINDS, WALK, accessLines, derivedOf, featureBlocks, inFeature, kindOf, scenarioCount, type Customer, type Kind, type Part, type WalkData, type WalkStep } from "@/lib/feature-walk";
import { HUE, NEUTRAL, alpha } from "@/lib/hue";

// The online shop's returns feature acted out a moment at a time: Ada's phone, as the scenarios describe it, with the
// lines each moment acts out lit in the feature and the parts they became lit on the return machine Trax derived from
// it. Each phrase is coloured by what it becomes. The machine and labels are the ones `trax machine from-gherkin`
// wrote (see src/lib/feature-walk.ts); the screens are drawn from them, not recorded.
const walk = data as unknown as WalkData;
const PACE_MS = 2800;
const MUTED = NEUTRAL.lineStrong;
const MUTED_TEXT = NEUTRAL.muted;
type Lit = Map<Part, { kind: Kind; now: boolean }>;

export default function FeatureWalk() {
  // 0 is before the first step; 1..WALK.length is the step just run.
  const [at, setAt] = useState(0);
  const [playing, setPlaying] = useState(false);
  const last = WALK.length;
  const step = at > 0 ? WALK[at - 1] : null;

  const running = playing && at < last;
  useEffect(() => {
    if (!running) return;
    const timer = setTimeout(() => setAt((a) => a + 1), at === 0 ? 700 : PACE_MS);
    return () => clearTimeout(timer);
  }, [running, at]);

  // Play once, the first time the demo is on screen, unless the reader prefers less motion.
  const root = useRef<HTMLDivElement>(null);
  const autoplayed = useRef(false);
  useEffect(() => {
    const node = root.current;
    if (!node || typeof IntersectionObserver === "undefined") return;
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    const observer = new IntersectionObserver(
      ([entry]) => {
        if (!entry.isIntersecting || autoplayed.current) return;
        autoplayed.current = true;
        observer.disconnect();
        setPlaying(true);
      },
      { threshold: 0.3 },
    );
    observer.observe(node);
    return () => observer.disconnect();
  }, []);

  const go = (to: number) => {
    autoplayed.current = true;
    setPlaying(false);
    setAt(Math.max(0, Math.min(last, to)));
  };

  // Every part lit so far keeps the colour it was lit in; the current moment's are bright.
  const lit = useMemo(() => {
    const seen: Lit = new Map();
    for (let i = 0; i < at; i++) {
      const s = WALK[i];
      for (const p of s.lit) if (!seen.has(p) || i === at - 1) seen.set(p, { kind: kindOf(s), now: i === at - 1 });
    }
    return seen;
  }, [at]);

  const derived = step ? derivedOf(walk, step.derived) : null;

  return (
    <div ref={root} className="flex flex-col gap-4">
      <ReplayToolbar
        caption={step?.says}
        hint="Play steps through the returns scenarios a phrase at a time, and shows what each phrase becomes. Back and Next step by hand."
        reserve="min-h-[4.5em] lg:min-h-[3em]"
      >
        <PrimaryButton onClick={() => (at >= last ? (go(0), setPlaying(true)) : setPlaying(true))} disabled={running}>
          {at >= last ? "Play again" : "Play"}
        </PrimaryButton>
        <StepButtons onBack={() => go(at - 1)} onNext={() => go(at + 1)} at={at} of={last} />
        <ToolButton onClick={() => go(0)} disabled={at === 0}>
          Start over
        </ToolButton>
        <span className="text-xs text-text-muted sm:ml-auto">Ada returns an order</span>
      </ReplayToolbar>

      {/* The phone beside the feature's scenarios, in the file's order, and the machine drawn wide across the full
          width under them, so its labels read at full size. Everything stacks on a phone. */}
      <div className="grid items-stretch gap-4 lg:grid-cols-[264px_minmax(0,1fr)]">
        <Phone customer={step?.ada ?? null} step={step} />
        <FeaturePanel at={at} />
      </div>
      <MachinePanel lit={lit} ada={step?.ada.state ?? null} />

      <CodeFold label="The derived files and what the colours mean, lit as it runs" pulse={at} color={step ? KINDS[kindOf(step)].color : undefined}>
        <div className="flex flex-col gap-4">
          <ul className="flex flex-wrap gap-x-5 gap-y-2 text-xs text-text-muted">
            {(Object.keys(KINDS) as Kind[]).map((k) => (
              <li key={k} className="flex items-center gap-2">
                <span className="inline-block size-2.5 rounded-sm" style={{ background: KINDS[k].color }} />
                {KINDS[k].label}
              </li>
            ))}
          </ul>
          <div className="grid gap-4 sm:grid-cols-2">
            <AccessPanel lit={lit} />
            <div className="flex min-w-0 flex-col rounded-lg border border-border bg-bg-primary">
              <PanelTitle>{derived ? derived.file : "derived"}</PanelTitle>
              <pre
                className="min-h-[132px] flex-auto overflow-x-auto px-3 py-2 font-mono text-[11px] leading-relaxed [overflow-wrap:anywhere] whitespace-pre-wrap"
                style={{ color: step ? KINDS[kindOf(step)].color : MUTED_TEXT }}
              >
                {derived?.text ?? "The part of the derived files the current line produced."}
              </pre>
            </div>
          </div>
        </div>
      </CodeFold>
    </div>
  );
}

function PanelTitle({ children }: { children: React.ReactNode }) {
  return <div className="border-b border-border px-3 py-2 font-mono text-[11px] text-text-muted">{children}</div>;
}

const KEYWORDS = /^(\s*)(Feature:|Background:|Scenario:|Given|When|Then|And)(.*)$/;

// The feature as written: the Background first, then every scenario the story uses, one card each, in the file's
// order and with the file's line numbers. Each phrase the story acts out is in its kind's colour; the card and lines of
// the current moment are marked.
function FeaturePanel({ at }: { at: number }) {
  const step = at > 0 ? WALK[at - 1] : null;
  const current = step ? step.marks.map((m) => m.line) : [];
  const ring = step ? KINDS[kindOf(step)].color : null;
  const marks = new Map<number, { phrase: string; kind: Kind }>();
  for (const s of WALK) for (const m of s.marks) if (!marks.has(m.line)) marks.set(m.line, { phrase: inFeature(m.phrase), kind: m.kind });
  const blocks = featureBlocks(walk);
  return (
    <div className="min-w-0 rounded-lg border border-border bg-bg-secondary">
      <div className="border-b border-border px-3 py-2 text-[11px] text-text-muted">
        <span className="font-mono">{walk.feature.file}</span>: the Background and {blocks.length - 1} of its {scenarioCount(walk)} scenarios.
        The numbers are the file&apos;s own lines.
      </div>
      <div className="grid gap-3 p-3 md:grid-cols-2 xl:grid-cols-3">
        {blocks.map((block) => {
          const on = block.some((l) => current.includes(l.n));
          return (
            <div
              key={block[0].n}
              className="min-w-0 rounded-md border bg-bg-primary py-1.5 transition-colors"
              style={{ borderColor: on && ring ? alpha(ring, 60) : "var(--border)" }}
            >
              {block.map(({ n, text }) => (
                <FeatureLine key={n} n={n} text={text} on={current.includes(n)} mark={marks.get(n)} />
              ))}
            </div>
          );
        })}
      </div>
    </div>
  );
}

function FeatureLine({ n, text, on, mark }: { n: number; text: string; on: boolean; mark?: { phrase: string; kind: Kind } }) {
  const m = KEYWORDS.exec(text);
  const body = (m ? m[3] : text).trimStart();
  let rest: React.ReactNode = body;
  if (mark && body.includes(mark.phrase)) {
    const color = KINDS[mark.kind].color;
    const i = body.indexOf(mark.phrase);
    rest = (
      <>
        {body.slice(0, i)}
        <span
          className="rounded-sm px-0.5 font-semibold"
          style={{ color, background: on ? alpha(color, 18) : undefined, boxShadow: on ? `0 0 0 1px ${alpha(color, 53)}` : undefined }}
        >
          {mark.phrase}
        </span>
        {body.slice(i + mark.phrase.length)}
      </>
    );
  }
  const heading = m?.[2].endsWith(":");
  return (
    <div className={`flex gap-2 pr-2 font-mono text-[11px] leading-[1.45] transition-colors ${on ? "bg-bg-hover" : ""}`}>
      <span className={`w-7 flex-none select-none text-right ${on ? "text-text-primary" : "text-text-muted"}`}>{n}</span>
      <span className={`min-w-0 text-text-secondary [overflow-wrap:anywhere] ${heading || !m ? "" : "pl-3"}`}>
        {m ? (
          <span className={heading ? "text-text-primary" : "font-semibold text-text-primary"}>{m[2]} </span>
        ) : null}
        {rest}
      </span>
    </div>
  );
}

type Box = { x: number; y: number; w: number; h: number };
// Drawn wide and short, so it spans the demo's width: the draft, the check, and the three ways a check ends, one above
// the other. Every state of the derived machine is drawn; the walk lights the ones it reaches.
const W = 150;
const box = (cx: number, cy: number, h = 48): Box => ({ x: cx - W / 2, y: cy - h / 2, w: W, h });
const MID = 122;
const DRAFT = box(300, MID, 52);
const CHECKING = box(600, MID, 64);
const ENDS: { state: string; cy: number; part: Part; label: string }[] = [
  { state: "Accepted", cy: 44, part: "edge:accepted", label: "yes" },
  { state: "Refused", cy: MID, part: "edge:refused", label: "no" },
  { state: "Unchecked", cy: 200, part: "edge:unchecked", label: "no answer" },
];
const END_X = 900 - W / 2;
const BUS_X = 740;

// order-return.ir.json drawn: its states, its two moves, and where the check's answer takes the return.
function MachinePanel({ lit, ada }: { lit: Lit; ada: string | null }) {
  const color = (p: Part) => {
    const l = lit.get(p);
    return l ? KINDS[l.kind].color : MUTED;
  };
  const strong = (p: Part) => lit.get(p)?.now ?? false;
  const text = (p: Part) => (lit.has(p) ? color(p) : MUTED_TEXT);
  const label = { fontSize: 14, textAnchor: "middle" as const };
  const right = (b: Box) => b.x + b.w;
  const dcx = DRAFT.x + W / 2;
  // Unlit routes first, so a lit one is drawn over the stretch they share.
  const ends = [...ENDS].sort((a, b) => Number(lit.has(a.part)) - Number(lit.has(b.part)));
  return (
    <div className="min-w-0 rounded-lg border border-border bg-bg-secondary">
      <div className="border-b border-border px-3 py-1.5 text-[11px] text-text-muted">
        <span className="font-mono">{walk.machine.file}</span>: the return&apos;s states and moves, derived from the scenarios, not written by hand
      </div>
      <svg viewBox="0 0 1100 236" className="block h-auto w-full" role="img" aria-label="Ada's return: a draft, sent to be checked, then accepted, refused or not checked">
        <text x={24} y={MID + 5} fontSize="15" style={{ fill: MUTED_TEXT }}>Ada&apos;s return</text>

        {/* Describe: from Draft back to Draft, keeping the order and the reason. */}
        <path d={`M${dcx - 30} ${DRAFT.y + DRAFT.h} C ${dcx - 30} ${MID + 66}, ${dcx + 30} ${MID + 66}, ${dcx + 30} ${DRAFT.y + DRAFT.h + 8}`} fill="none" style={{ stroke: color("edge:Describe") }} strokeWidth={strong("edge:Describe") ? 2.25 : 1.8} />
        <Head x={dcx + 30} y={DRAFT.y + DRAFT.h} dx={0} dy={-1} color={color("edge:Describe")} />
        <text x={dcx + 40} y={MID + 62} fontSize="13.5" style={{ fill: text("edge:Describe") }}>fills in</text>

        <Edge x1={right(DRAFT)} y1={MID} x2={CHECKING.x} y2={MID} color={color("edge:Send")} strong={strong("edge:Send")} />
        <text {...label} x={(right(DRAFT) + CHECKING.x) / 2} y={MID - 10} fontWeight={600} style={{ fill: text("edge:Send") }}>sends</text>
        <text {...label} x={(right(DRAFT) + CHECKING.x) / 2} y={MID + 22} fontSize={13.5} style={{ fill: text("guard:Send") }}>with a reason</text>

        {ends.map((e) => (
          <g key={e.part}>
            <path d={`M${right(CHECKING)} ${MID} H${BUS_X} V${e.cy} H${END_X - 6}`} fill="none" style={{ stroke: color(e.part) }} strokeWidth={strong(e.part) ? 2.25 : 1.5} />
            <Head x={END_X} y={e.cy} dx={1} dy={0} color={color(e.part)} />
            <text {...label} fontSize={13.5} x={(BUS_X + END_X) / 2} y={e.cy - 8} style={{ fill: text(e.part) }}>{e.label}</text>
          </g>
        ))}

        <State name="Draft" box={DRAFT} ada={ada} lit={lit} />
        <State name="Checking" box={CHECKING} ada={ada} lit={lit} sub={{ text: "runs the order check", color: text("work:Checking") }} />
        {ENDS.map((e) => (
          <State key={e.state} name={e.state} box={box(900, e.cy)} ada={ada} lit={lit} />
        ))}
      </svg>
    </div>
  );
}

function State({ name, box: b, ada, lit, sub }: { name: string; box: Box; ada: string | null; lit: Lit; sub?: { text: string; color: string } }) {
  const here = ada === name;
  const l = lit.get(`state:${name}`);
  const c = l ? KINDS[l.kind].color : here ? KINDS.state.color : MUTED;
  return (
    <g>
      <rect x={b.x} y={b.y} width={b.w} height={b.h} rx={7} style={{ fill: here ? alpha(KINDS.state.color, 12) : "var(--bg-secondary)", stroke: c }} strokeWidth={l?.now || here ? 2.2 : 1.4} />
      <text x={b.x + b.w / 2} y={b.y + (here || sub ? 20 : b.h / 2 + 5)} textAnchor="middle" fontSize="15.5" fontWeight="600" style={{ fill: l || here ? NEUTRAL.text : MUTED_TEXT }}>
        {name}
      </text>
      {sub && (
        <text x={b.x + b.w / 2} y={b.y + 37} textAnchor="middle" fontSize="11.5" style={{ fill: sub.color }}>
          {sub.text}
        </text>
      )}
      {here && (
        <text x={b.x + b.w / 2} y={b.y + b.h - 7} textAnchor="middle" fontSize="12" style={{ fill: KINDS.state.color }}>
          Ada
        </text>
      )}
    </g>
  );
}

function Edge({ x1, y1, x2, y2, color, strong }: { x1: number; y1: number; x2: number; y2: number; color: string; strong?: boolean }) {
  const len = Math.hypot(x2 - x1, y2 - y1);
  const dx = (x2 - x1) / len;
  const dy = (y2 - y1) / len;
  return (
    <>
      <line x1={x1} y1={y1} x2={x2 - dx * 6} y2={y2 - dy * 6} style={{ stroke: color }} strokeWidth={strong ? 2.25 : 1.5} />
      <Head x={x2} y={y2} dx={dx} dy={dy} color={color} />
    </>
  );
}

function Head({ x, y, dx, dy, color }: { x: number; y: number; dx: number; dy: number; color: string }) {
  const bx = x - dx * 8;
  const by = y - dy * 8;
  return <polygon points={`${x},${y} ${bx - dy * 4},${by + dx * 4} ${bx + dy * 4},${by - dx * 4}`} style={{ fill: color }} />;
}

// Every line of access.txt: who may start, send each move and read, each derived from the scenarios.
function AccessPanel({ lit }: { lit: Lit }) {
  return (
    <div className="min-w-0 rounded-lg border border-border bg-bg-primary">
      <PanelTitle>{walk.access.file}</PanelTitle>
      <ul className="px-3 py-2 font-mono text-[11.5px] leading-[1.8]">
        {accessLines(walk).map((l) => {
          const on = lit.get(`access:${l}` as Part);
          const c = on ? KINDS[on.kind].color : undefined;
          return (
            <li key={l} className="rounded-sm px-1" style={{ color: c ?? MUTED_TEXT, background: on?.now && c ? alpha(c, 14) : undefined, fontWeight: on ? 600 : undefined }}>
              {l}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

// The colour each state of a return is drawn in, as the checkout's states are in the sections below.
const RETURN_HUE: Record<string, string> = {
  Draft: HUE.slate,
  Checking: HUE.gold,
  Accepted: HUE.greenDeep,
  Refused: HUE.rose,
  Unchecked: HUE.rose,
};

// Ada's app, as the scenarios describe it, in the shop's own layout: the returns view's status and reason, the
// order and reason fields and the Send button the machine offers in the return's state, and what the server last
// told her.
function Phone({ customer, step }: { customer: Customer | null; step: WalkStep | null }) {
  const fields = walk.glossary.glossary.views.returns?.fields;
  const labels = fields?.status.labels ?? {};
  const state = customer?.state ?? null;
  const label = state ? labels[state] : null;
  // The moves the derived machine has from this state: the app offers Send only where there is one.
  const canSend = state ? walk.machine.ir.transitions.some((t) => t.from === state && t.trigger === "Send") : false;
  const acting = step?.actor === "Ada";
  const ring = acting && step ? KINDS[kindOf(step)].color : null;
  const pressed = acting && step?.lit.includes("edge:Send");
  const filling = acting && step?.lit.includes("edge:Describe");
  const viewLit = acting && step?.lit.includes("view:returns");
  const order = customer?.orderId ? `${customer.orderId.slice(0, 8)}…` : "";
  const fieldStyle = filling ? { borderColor: KINDS.command.color } : undefined;
  const color = viewLit ? KINDS.view.color : state ? RETURN_HUE[state] : "var(--text-muted)";
  // Sent, then checked, then how it ended: the end shown is the one it reached, or Accepted while it has none.
  const end = state && ["Refused", "Unchecked"].includes(state) ? state : "Accepted";
  const steps = ["Draft", "Checking", end];
  const reached = state ? steps.indexOf(state) : -1;
  return (
    <PhoneFrame ring={ring}>
      <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-bg-primary">
        <div className="border-b border-border px-4 pb-3 pt-4">
          <div className="flex items-center gap-2">
            <p className="text-[11px] font-semibold uppercase tracking-wider text-text-muted">Your return</p>
            {state && (
              <span className="ml-auto flex h-5 w-5 items-center justify-center rounded-full bg-bg-tertiary text-[10px] font-semibold text-text-secondary">
                A
              </span>
            )}
          </div>
          <p className="text-xs text-text-secondary">The shop</p>
          <p className="mt-3 text-xl font-semibold transition-colors" style={{ color }}>
            {label ?? "Not signed in"}
          </p>
          <ol className="mt-3 flex flex-wrap items-center gap-x-1 gap-y-1 text-[10px] text-text-muted" aria-label="The return's states">
            {steps.map((s, i) => {
              const c = RETURN_HUE[s];
              const at = reached < 0 ? "ahead" : i < reached ? "past" : i === reached ? "current" : "ahead";
              return (
                <li key={s} className="flex items-center gap-1">
                  {i > 0 && <span className="h-px w-1.5 bg-border" />}
                  <span
                    className="h-2 w-2 rounded-full border border-border"
                    style={at === "ahead" ? undefined : { borderColor: c, background: at === "current" ? c : "transparent" }}
                  />
                  <span style={at === "current" ? { color: c } : undefined}>{labels[s] ?? s}</span>
                </li>
              );
            })}
          </ol>
        </div>
        {state !== null && (
          <div className="flex min-h-0 flex-1 flex-col gap-2.5 overflow-y-auto px-4 py-3 text-xs">
            <label className="flex flex-col gap-1">
              <span className="text-text-muted">Order</span>
              <span
                className="rounded-md border border-border bg-bg-secondary px-3 py-1.5 font-mono text-sm transition-colors"
                style={state === "Draft" ? fieldStyle : undefined}
              >
                {order ? <span className="text-text-primary">{order}</span> : <span className="text-text-muted">Order number</span>}
              </span>
            </label>
            <label className="flex flex-col gap-1">
              <span className="text-text-muted">Why are you sending it back?</span>
              <span
                className="min-h-[2.1rem] rounded-md border border-border bg-bg-secondary px-3 py-1.5 text-sm transition-colors"
                style={viewLit ? { borderColor: KINDS.view.color, color: KINDS.view.color } : state === "Draft" ? fieldStyle : undefined}
              >
                {customer?.reason ? <span className="text-text-primary">{customer.reason}</span> : <span className="text-text-muted">A few words</span>}
              </span>
            </label>
            {customer?.told ? (
              <p
                role="alert"
                className="rounded-md border px-3 py-1.5"
                style={{ borderColor: alpha(KINDS.guard.color, 53), color: KINDS.guard.color }}
              >
                {customer.told}
              </p>
            ) : null}
          </div>
        )}
        {state === "Draft" && (
          <div className="border-t border-border px-4 py-3">
            <button
              type="button"
              tabIndex={-1}
              disabled={!canSend}
              className="block w-full rounded-md px-3 py-1.5 text-center text-xs font-medium transition-colors disabled:opacity-30"
              style={{
                background: pressed ? KINDS.command.color : "var(--accent-muted)",
                color: pressed ? "var(--bg-primary)" : NEUTRAL.text,
              }}
            >
              Send
            </button>
          </div>
        )}
      </div>
    </PhoneFrame>
  );
}
