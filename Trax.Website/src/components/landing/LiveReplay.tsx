"use client";

import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import CodeFold from "./CodeFold";
import PhoneFrame from "./PhoneFrame";
import ReplayToolbar, { PrimaryButton, ToolButton } from "./ReplayToolbar";
import { useFitCode } from "./useFitCode";
import data from "@/data/live-recordings.json";
import {
  busy,
  describe,
  fileName,
  focusOf,
  movesOf,
  outsiderOf,
  pageOf,
  playedAt,
  timeOf,
  STATE_LABEL,
  type CheckoutPage,
  type Described,
  type LivePlayback,
  type LiveRecordings,
} from "@/lib/live-replay";
import { STAGES, stageOfState } from "@/lib/order-replay";
import { replayNow } from "@/lib/replay-pace";
import { HUE, NEUTRAL } from "@/lib/hue";

// Recorded from the book's shop by Trax.Samples/book/ShopfrontRecordings. Re-record when the checkout machine, the
// order workflow or the storefront's documents change.
const recording = data as unknown as LiveRecordings;
const scenario = recording.scenarios[0];
const MOVES = movesOf(scenario);
const SOURCES = [recording.source, recording.train.source];

export default function LiveReplay() {
  const [playback, setPlayback] = useState<LivePlayback | null>(null);
  const [now, setNow] = useState(0);
  const [auto, setAuto] = useState(false);
  const playing = busy(MOVES, playback, now);
  const at = timeOf(MOVES, playback, now);
  const done = playback?.done ?? 0;

  useEffect(() => {
    if (!playing) return;
    const timer = setInterval(() => setNow(replayNow()), 60);
    return () => clearInterval(timer);
  }, [playing]);

  const next = useCallback(() => {
    if (done >= MOVES.length || busy(MOVES, playback, replayNow())) return;
    const started = replayNow();
    setNow(started);
    setPlayback({ done: done + 1, startedAt: started });
  }, [done, playback]);
  const start = useCallback(() => {
    setPlayback(null);
    setAuto(true);
  }, []);
  const reset = () => {
    setAuto(false);
    setPlayback(null);
  };

  // Played by itself, each move starts a moment after the last one has finished showing.
  useEffect(() => {
    if (!auto || playing || done >= MOVES.length) return;
    const timer = setTimeout(next, done === 0 ? 0 : 1000);
    return () => clearTimeout(timer);
  }, [auto, playing, done, next]);

  // Start the first time the demo is on screen, unless the reader prefers less motion.
  const root = useRef<HTMLDivElement>(null);
  const started = useRef(false);
  useEffect(() => {
    const node = root.current;
    if (!node || typeof IntersectionObserver === "undefined") return;
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    const observer = new IntersectionObserver(
      ([entry]) => {
        if (!entry.isIntersecting || started.current) return;
        started.current = true;
        observer.disconnect();
        setAuto(true);
      },
      { threshold: 0.2 },
    );
    observer.observe(node);
    return () => observer.disconnect();
  }, []);

  const upNext = MOVES[done];
  const played = useMemo(() => playedAt(scenario, at), [at]);

  return (
    <div ref={root} className="flex flex-col gap-4">
      <div className="grid items-center gap-4 lg:grid-cols-[minmax(0,1.5fr)_minmax(0,1fr)_minmax(0,1fr)]">
        <Laptop at={at} />
        <AdasPhone at={at} />
        <BosPhone at={at} />
      </div>

      <ReplayToolbar
        caption={done > 0 ? `${done}. ${MOVES[done - 1].label}` : null}
        hint="Play runs the checkout against the recording, or step through it with Next."
      >
        <PrimaryButton onClick={done >= MOVES.length ? start : () => setAuto(true)} disabled={auto && done < MOVES.length}>
          {done >= MOVES.length && !playing ? "Play again" : "Play"}
        </PrimaryButton>
        <ToolButton
          onClick={() => {
            setAuto(false);
            next();
          }}
          disabled={playing || !upNext}
        >
          {upNext ? `Next: ${upNext.label}` : "Done"}
        </ToolButton>
        <ToolButton onClick={reset} disabled={!playback}>
          Reset
        </ToolButton>
      </ReplayToolbar>

      <CodeFold label="What each screen sent and received, and the code that ran" pulse={played.length} color={latestTone(played)}>
        <div className="grid gap-4 lg:grid-cols-[minmax(0,5fr)_minmax(0,7fr)]">
          <UnderTheHood played={played} />
          <CodePanel played={played} />
        </div>
      </CodeFold>
    </div>
  );
}

function PanelTitle({ children }: { children: React.ReactNode }) {
  return (
    <div className="flex items-center gap-3 border-b border-border px-4 py-2 text-[11px] font-semibold uppercase tracking-wider text-text-muted">
      {children}
    </div>
  );
}

/** Scrolls a box to its end when `count` changes, without moving the page. */
function useStickToEnd(count: number) {
  const box = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    if (box.current) box.current.scrollTop = box.current.scrollHeight;
  }, [count]);
  return box;
}

// How long, in recording time, a screen marks a change it was just pushed.
const FRESH_MS = 900;
const STEPS = ["Cart", "Address", "Payment", "Placing", "Placed"];
const money = (n: number) => `$${n.toFixed(2)}`;

/** Ada's checkout as the shop's page draws it: the state, how far along it is, and what she has filled in. */
function CheckoutScreen({ page, at }: { page: CheckoutPage; at: number }) {
  const stage = page.state ? stageOfState(page.state) : null;
  const color = stage ? STAGES[stage].color : "var(--text-muted)";
  const fresh = page.pushedAt != null && at - page.pushedAt < FRESH_MS;
  const reached = page.state ? STEPS.indexOf(page.state) : -1;
  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-bg-primary">
      <div className="border-b border-border px-4 pb-3 pt-4">
        <div className="flex items-center gap-2">
          <p className="text-[11px] font-semibold uppercase tracking-wider text-text-muted">Your checkout</p>
          {page.live && <span className="ml-auto rounded-full border border-accent/40 px-2 py-px text-[10px] text-accent-bright">live</span>}
        </div>
        <p className="text-xs text-text-secondary">The shop</p>
        <p className="mt-3 text-xl font-semibold transition-colors" style={{ color }}>
          {page.state ? (STATE_LABEL[page.state] ?? page.state) : "Not started"}
        </p>
        <p className={`mt-0.5 min-h-[1.5em] text-xs transition-colors duration-300 ${fresh ? "text-accent-bright" : "text-text-muted"}`}>
          {page.revision != null ? `${fresh ? "Updated just now" : "Up to date"} · revision ${page.revision}` : ""}
        </p>
        <ol className="mt-3 flex flex-wrap items-center gap-x-1 gap-y-1 text-[10px] text-text-muted" aria-label="The checkout's states">
          {STEPS.map((label, i) => {
            const c = STAGES[stageOfState(label)].color;
            const at = i < reached ? "past" : i === reached ? "current" : "ahead";
            return (
              <li key={label} className="flex items-center gap-1">
                {i > 0 && <span className="h-px w-1.5 bg-border" />}
                <span
                  className="h-2 w-2 rounded-full border border-border"
                  style={at === "ahead" ? undefined : { borderColor: c, background: at === "current" ? c : "transparent" }}
                />
                <span style={at === "current" ? { color: c } : undefined}>{label}</span>
              </li>
            );
          })}
        </ol>
      </div>
      <dl className="flex min-h-0 flex-1 flex-col gap-2.5 overflow-y-auto px-4 py-3 text-xs">
        <Field name="Cart">
          {page.cart.length ? page.cart.map((l) => `${l.quantity} × ${l.name}  ${money(l.quantity * l.unitPrice)}`).join(", ") : null}
        </Field>
        <Field name="Send to">{page.address}</Field>
        <Field name="Pay by">{page.payment}</Field>
        {page.order && <p className="text-text-muted">{page.order}</p>}
      </dl>
      {page.action && (
        <div className="border-t border-border px-4 py-3">
          <span
            className={`block rounded-md px-3 py-1.5 text-center text-xs font-medium transition-colors ${
              page.action.pressed ? "bg-accent text-accent-ink" : "border border-border text-text-muted"
            }`}
          >
            {page.action.label}
          </span>
        </div>
      )}
    </div>
  );
}

function Field({ name, children }: { name: string; children: React.ReactNode }) {
  return (
    <div className="flex gap-3">
      <dt className="w-14 shrink-0 text-text-muted">{name}</dt>
      <dd className={children ? "text-text-primary" : "text-text-muted/60"}>{children ?? "Not yet"}</dd>
    </div>
  );
}

/** Ada's laptop: a browser window on the shop, with the button she presses next. */
function Laptop({ at }: { at: number }) {
  return (
    <div className="mx-auto flex w-full max-w-[460px] flex-col">
      <div className="flex h-[380px] flex-col overflow-hidden rounded-t-xl border-[6px] border-b-0 border-[var(--phone-bezel)] bg-[var(--phone-body)]">
        <div className="flex h-7 flex-none items-center gap-1.5 border-b border-border bg-bg-secondary px-3">
          {[0, 1, 2].map((i) => (
            <span key={i} className="h-2 w-2 rounded-full bg-text-muted/40" />
          ))}
          <span className="ml-3 flex-1 truncate rounded bg-bg-primary px-2 py-0.5 font-mono text-[10px] text-text-muted">shop.example/checkout</span>
        </div>
        <CheckoutScreen page={pageOf(scenario, "laptop", at)} at={at} />
      </div>
      <div className="h-3 rounded-b-xl bg-[var(--phone-bezel)]" />
      <p className="mt-2 text-center text-xs text-text-muted">Ada, on her laptop</p>
    </div>
  );
}

function AdasPhone({ at }: { at: number }) {
  return (
    <div className="flex min-w-0 flex-col items-center">
      <PhoneFrame>
        <CheckoutScreen page={pageOf(scenario, "phone", at)} at={at} />
      </PhoneFrame>
      <p className="mt-2 text-center text-xs text-text-muted">Ada, on her phone</p>
    </div>
  );
}

/** Grace has the id of Ada's checkout and asks for it; the shop answers as if there were none. */
function BosPhone({ at }: { at: number }) {
  const { asks } = outsiderOf(scenario, at);
  const refused = asks.some((a) => a.answer != null);
  return (
    <div className="flex min-w-0 flex-col items-center">
      <PhoneFrame>
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-bg-primary">
          <div className="border-b border-border px-4 pb-3 pt-4">
            <p className="text-[11px] font-semibold uppercase tracking-wider text-text-muted">A checkout by its id</p>
            <p className="text-xs text-text-secondary">The shop · signed in as Grace</p>
            <p className="mt-3 text-xl font-semibold" style={{ color: refused ? STAGES.failed.color : "var(--text-muted)" }}>
              {refused ? "No such checkout" : asks.length ? "Asking..." : "Nothing asked yet"}
            </p>
          </div>
          <div className="flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto px-4 py-3 text-xs">
            {asks.map((a) => (
              <div key={a.key}>
                <p className="text-text-primary">{a.label}</p>
                <p className="mt-0.5 leading-relaxed" style={{ color: a.answer ? STAGES.failed.color : undefined }}>
                  {a.answer ?? "Waiting for the shop"}
                </p>
              </div>
            ))}
          </div>
        </div>
      </PhoneFrame>
      <p className="mt-2 text-center text-xs text-text-muted">Grace, another customer</p>
    </div>
  );
}

// The colour of the latest thing shown, as the log below draws it, for the fold's bar.
const TONE_HEX: Record<Described["tone"], string> = { out: HUE.blue, in: HUE.green, event: HUE.amber, refused: HUE.red, info: NEUTRAL.muted };
function latestTone(played: ReturnType<typeof playedAt>): string | undefined {
  const last = played.at(-1);
  return last ? TONE_HEX[describe(last).tone] : undefined;
}

const TONES: Record<Described["tone"], string> = {
  out: "text-info",
  in: "text-accent-bright",
  event: "text-signal",
  refused: "text-derail",
  info: "text-text-muted",
};

function UnderTheHood({ played }: { played: ReturnType<typeof playedAt> }) {
  const box = useStickToEnd(played.length);
  return (
    <div className="flex min-w-0 flex-col overflow-hidden rounded-lg border border-border bg-bg-secondary">
      <PanelTitle>Under the hood</PanelTitle>
      <div ref={box} className="h-[380px] overflow-y-auto px-2 py-2">
        {played.length === 0 && (
          <p className="px-2 py-1 text-sm text-text-muted">
            Every GraphQL request and answer, and every WebSocket push, appears here as it happens.
          </p>
        )}
        {played.map((entry) => {
          const d = describe(entry);
          return (
            <div key={entry.id} className="flex flex-wrap items-baseline gap-x-2 rounded px-2 py-1.5 hover:bg-bg-tertiary/60">
              <span className="rounded border border-border px-1 font-mono text-[10px] uppercase text-text-muted">{d.channel}</span>
              <span className="text-xs text-text-secondary">{d.who}</span>
              <span className={`font-mono text-xs ${TONES[d.tone]}`}>{d.title}</span>
              {entry.ms != null && <span className="text-[11px] text-text-muted">{entry.ms} ms</span>}
            </div>
          );
        })}
      </div>
    </div>
  );
}

// The words that carry the feature, picked out in the code.
const TOKEN =
  /(\b(?:Start|On|Get|Watch|Discard|OwnerOnly|Requires|Invoke|Chain|Gate|TraxRunProgress|TraxAuthorize|TraxMutation)\b)|("[^"]*")|(\b(?:public|class|protected|override|static|new|return)\b)/g;

function highlight(line: string) {
  const parts: React.ReactNode[] = [];
  let last = 0;
  for (const m of line.matchAll(TOKEN)) {
    if (m.index > last) parts.push(line.slice(last, m.index));
    const tone = m[1] ? "text-signal" : m[2] ? "text-accent-bright" : "text-text-muted";
    parts.push(
      <span key={m.index} className={tone}>
        {m[0]}
      </span>,
    );
    last = m.index + m[0].length;
  }
  parts.push(line.slice(last));
  return parts;
}

function latestFocus(played: ReturnType<typeof playedAt>) {
  for (let i = played.length - 1; i >= 0; i--) {
    const f = focusOf(recording, played[i]);
    if (f) return { ...f, id: played[i].id };
  }
  return null;
}

function CodePanel({ played }: { played: ReturnType<typeof playedAt> }) {
  // The latest event that exercised one of the files: the panel follows it, until the reader picks a file.
  const focus = latestFocus(played);
  const [picked, setPicked] = useState<{ file: string; after: number } | null>(null);
  const followed = picked && (focus?.id ?? -1) <= picked.after ? picked.file : (focus?.file ?? fileName(SOURCES[0].file));
  const source = SOURCES.find((s) => fileName(s.file) === followed) ?? SOURCES[0];

  const lines = useMemo(() => source.code.split("\n"), [source.code]);
  const first = Math.max(
    lines.findIndex((l) => /^(\[|public )/.test(l)),
    0,
  );
  let last = lines.length;
  while (last > 0 && lines[last - 1].trim() === "") last--;
  const highlighted = focus && focus.file === fileName(source.file) ? focus.line : -1;

  const pane = useRef<HTMLPreElement>(null);
  useFitCode(pane, source.file, 11.5);
  useLayoutEffect(() => {
    const p = pane.current;
    const row = p?.querySelector<HTMLElement>("[data-highlighted]");
    if (!p || !row) return;
    const top = row.offsetTop - p.offsetTop;
    if (top < p.scrollTop || top > p.scrollTop + p.clientHeight - 40) p.scrollTop = Math.max(0, top - p.clientHeight / 3);
  }, [highlighted, source.file]);

  return (
    <div className="flex min-w-0 flex-col overflow-hidden rounded-lg border border-border bg-bg-secondary">
      <div className="flex flex-wrap gap-x-1 border-b border-border px-2 pt-1.5">
        {SOURCES.map((s) => {
          const name = fileName(s.file);
          return (
            <button
              key={s.file}
              onClick={() => setPicked({ file: name, after: focus?.id ?? -1 })}
              className={`-mb-px border-b-2 px-2 py-1.5 font-mono text-[11px] transition-colors ${
                name === fileName(source.file) ? "border-accent text-text-primary" : "border-transparent text-text-muted hover:text-text-secondary"
              }`}
            >
              {name}
            </button>
          );
        })}
      </div>
      <pre ref={pane} className="relative h-[340px] overflow-auto py-3 font-mono text-[11.5px] leading-[1.65] text-text-secondary">
        {lines.slice(first, last).map((line, offset) => {
          const i = first + offset;
          return (
            <div
              key={`${source.file}:${i}`}
              data-highlighted={i === highlighted ? "" : undefined}
              className={`flex w-max min-w-full border-l-2 pr-4 transition-colors duration-200 ${
                i === highlighted ? "border-signal bg-signal/10" : "border-transparent"
              }`}
            >
              <span className="mr-3 w-8 shrink-0 select-none text-right text-text-muted/60">{i + 1}</span>
              <span className="whitespace-pre">{highlight(line)}</span>
            </div>
          );
        })}
      </pre>
    </div>
  );
}
