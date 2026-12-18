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
  playedAt,
  timeOf,
  viewOf,
  type Described,
  type LivePlayback,
  type LiveRecordings,
  type Screen,
} from "@/lib/live-replay";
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

      <div className="grid gap-4 lg:grid-cols-3">
        <ScreenView screen="laptop" title="Ada" subtitle="her laptop" at={at} />
        <ScreenView screen="phone" title="Ada" subtitle="her phone" at={at} />
        <ScreenView screen="outsider" title="Bo" subtitle="another customer" at={at} />
      </div>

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

function ScreenView({ screen, title, subtitle, at }: { screen: Screen; title: string; subtitle: string; at: number }) {
  const view = viewOf(scenario, screen, at);
  const box = useStickToEnd(view.lines.length);
  return (
    <div className="flex min-w-0 justify-center">
      <PhoneFrame height="h-[440px] lg:h-[500px]">
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden bg-bg-primary">
          <div className="border-b border-border px-4 pb-2.5 pt-3">
            <div className="flex items-center gap-2">
              <span className="text-sm font-semibold text-text-primary">{title}</span>
              {view.live && (
                <span className="ml-auto rounded-full border border-accent/40 px-2 py-px text-[10px] text-accent-bright">live</span>
              )}
            </div>
            <p className="mt-0.5 font-mono text-[11px] text-text-muted">{subtitle}</p>
          </div>
          <div ref={box} className="flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto px-3 py-3">
            {view.lines.length === 0 && (
              <p className="text-sm text-text-muted">{screen === "outsider" ? "Signed in as Bo." : "Her checkout."}</p>
            )}
            {view.lines.map((line) =>
              line.kind === "system" ? (
                <p key={line.key} className="text-center text-xs text-text-muted">
                  {line.text}
                </p>
              ) : (
                <div key={line.key} className={`flex flex-col ${line.kind === "mine" ? "items-end" : "items-start"}`}>
                  <span
                    className={`max-w-[85%] rounded-2xl px-3 py-1.5 text-sm ${
                      line.kind === "mine"
                        ? "bg-accent text-accent-ink"
                        : line.kind === "refused"
                          ? "border border-derail/40 bg-derail/10 text-text-primary"
                          : "bg-bg-tertiary text-text-primary"
                    }`}
                  >
                    {line.text}
                  </span>
                </div>
              ),
            )}
          </div>
        </div>
      </PhoneFrame>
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
