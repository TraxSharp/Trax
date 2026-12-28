"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import data from "@/data/deploy-recordings.json";
import shopData from "@/data/release-recordings.json";
import type { DeployRecordings } from "@/lib/deploy-replay";
import {
  LABELS,
  SIMULATED_CAPTION,
  STORY_MS,
  captionAt,
  counterAt,
  sourceLabel,
  stepAt,
  storyOf,
  storyTimeOf,
  healthOf,
  type ShopRecordings,
  type Story,
  type StoryKind,
  type StoryTarget,
} from "@/lib/release-story";
import { HUE, NEUTRAL, alpha } from "@/lib/hue";
import { useMediaQuery, useOnScreen } from "./useOnScreen";
import StepButtons from "./StepButtons";
import { ToolSelect } from "./ReplayToolbar";

// One release, recorded: the terminal on one side, and on the other a timeline of the old version, the new one, the job
// the release waited for and every request people sent while it ran. The normal release is the shop's, recorded in the
// test runner as two versions of its hub and worker taking trax deploy's steps; the broken one is the recorded
// Kubernetes run of the DistributedWorkers sample (src/lib/release-story.ts says how). AWS is simulated and says so,
// and has no terminal.
// It plays once, at the speed chosen, and stops at the end. Back and Next, a step's pill, or a drag along the timeline
// stop it where the reader put it, as the other demos do.
const recordings = data as unknown as DeployRecordings;
const shop = shopData as unknown as ShopRecordings;
const SPEEDS = [1, 2, 4];

export default function ReleaseStory() {
  const [kind, setKind] = useState<StoryKind>("normal");
  const [target, setTarget] = useState<StoryTarget>("kubernetes");
  const [at, setAt] = useState(0);
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState(1);
  // Whether the reader or the page has moved the clock yet; until then the whole release shows.
  const [started, setStarted] = useState(false);
  // Where the clock is, for it to carry on from when it stops off screen or on Pause.
  const clock = useRef(0);
  const story = useMemo(() => storyOf(recordings, shop, kind, target), [kind, target]);
  const root = useRef<HTMLDivElement>(null);
  // Plays the first time it is on screen, unless the reader prefers less motion, and stops while it is not.
  const onScreen = useOnScreen(root, () => {
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    clock.current = 0;
    setStarted(true);
    setPlaying(true);
  });
  const running = playing && onScreen;
  // One picture, laid out for the screen it is on; both, hidden by width, only before the page knows it.
  const wide = useMediaQuery("(min-width: 1024px)");

  useEffect(() => {
    if (!running) return;
    let last = performance.now();
    const timer = setInterval(() => {
      const now = performance.now();
      const next = Math.min(STORY_MS, clock.current + (now - last) * speed);
      last = now;
      clock.current = next;
      setAt(next);
      if (next >= STORY_MS) setPlaying(false);
    }, 40);
    return () => clearInterval(timer);
  }, [running, speed]);

  const play = (from: number) => {
    clock.current = from;
    setAt(from);
    setStarted(true);
    setPlaying(true);
  };
  // Stops the clock where the reader put it.
  const seek = (t: number) => {
    const to = Math.max(0, Math.min(STORY_MS, t));
    clock.current = to;
    setAt(to);
    setStarted(true);
    setPlaying(false);
  };
  const choose = (apply: () => void) => {
    apply();
    setAt(0);
    clock.current = 0;
  };

  if (!story) return null;
  // Until it first plays (and for a reader who prefers less motion) the whole release shows.
  const shown = started ? at : STORY_MS;
  const step = stepAt(story, shown);
  const counter = counterAt(story, shown);
  const labels = LABELS[story.source];

  return (
    <div ref={root} className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <div className="flex flex-wrap gap-1.5" role="group" aria-label="Which release">
          <Pill on={kind === "normal"} onClick={() => choose(() => setKind("normal"))}>
            A normal release
          </Pill>
          <Pill on={kind === "broken"} onClick={() => choose(() => setKind("broken"))}>
            A broken release
          </Pill>
        </div>
        {/* Only the broken release has a second picture: the shop's release was recorded once, in the test runner. */}
        {kind === "broken" && (
        <div className="flex gap-1 rounded-full border border-border p-0.5" role="group" aria-label="Where it runs">
          {(["kubernetes", "aws"] as StoryTarget[]).map((t) => (
            <button
              key={t}
              onClick={() => choose(() => setTarget(t))}
              aria-pressed={target === t}
              className={`rounded-full px-3 py-1 text-sm transition-colors ${target === t ? "bg-accent/15 text-accent-bright" : "text-text-secondary hover:text-text-primary"}`}
            >
              {t === "kubernetes" ? "Kubernetes" : "AWS"}
            </button>
          ))}
        </div>
        )}
      </div>

      <div className="relative overflow-hidden rounded-lg border border-border bg-bg-secondary">
        <div className="flex flex-wrap items-center gap-2 px-3 pt-3 text-xs">
          <span className="font-mono text-text-secondary">{sourceLabel(story)}</span>
          {story.simulated && (
            <span className="rounded border px-2 py-0.5 text-[11px] font-semibold uppercase tracking-wider" style={{ borderColor: HUE.amber, color: HUE.amber }}>
              Simulated
            </span>
          )}
        </div>
        {wide === null ? (
          <>
            <div className="hidden lg:block">
              <Picture story={story} at={shown} labels={labels} compact={false} onSeek={seek} />
            </div>
            <div className="lg:hidden">
              <Picture story={story} at={shown} labels={labels} compact onSeek={seek} />
            </div>
          </>
        ) : (
          <Picture story={story} at={shown} labels={labels} compact={!wide} onSeek={seek} />
        )}
        <Steps story={story} at={shown} onSeek={seek} />
      </div>

      <div className="flex flex-wrap items-baseline justify-between gap-x-6 gap-y-1">
        <p className="min-h-[3em] max-w-2xl text-text-primary sm:min-h-[1.5em]" aria-live="polite">
          {captionAt(story, shown)}
        </p>
        {counter ? (
          <p className="font-mono text-sm">
            <span className="text-text-primary">requests answered {counter.answered}</span>
            <span className="text-text-muted"> · </span>
            <span style={{ color: counter.failed ? HUE.redSoft : undefined }} className={counter.failed ? "" : "text-text-secondary"}>
              failed {counter.failed}
            </span>
          </p>
        ) : (
          <p className="font-mono text-sm text-text-muted">no requests measured</p>
        )}
      </div>
      {/* What drives the picture sits under it, after the line saying what it shows; the choice of release stays on top. */}
      <div className="flex flex-wrap items-center gap-3" role="group" aria-label="Playback">
        <ToolSelect label="Speed" value={speed} onChange={(e) => setSpeed(Number(e.target.value))}>
          {SPEEDS.map((x) => (
            <option key={x} value={x}>
              {x}×
            </option>
          ))}
        </ToolSelect>
        <button
          onClick={() => (playing ? setPlaying(false) : play(shown >= STORY_MS ? 0 : shown))}
          className="w-24 rounded-md border border-border bg-bg-tertiary px-3 py-1.5 text-sm text-text-primary hover:border-accent/60"
        >
          {playing ? "Pause" : shown >= STORY_MS && started ? "Play again" : "Play"}
        </button>
        <div className="w-56">
          <StepButtons
            at={step + 1}
            of={story.steps.length}
            onBack={() => seek(step <= 0 ? 0 : story.steps[step - 1].at)}
            onNext={() => seek(story.steps[Math.min(story.steps.length - 1, step + 1)].at)}
          />
        </div>
      </div>

      <p className="text-xs leading-relaxed text-text-muted">
        {story.simulated ? (
          <span style={{ color: HUE.amber }}>{SIMULATED_CAPTION}</span>
        ) : story.source === "runner" ? (
          <>
            Recorded in the test runner, where there is no cluster, so this is not a recorded trax deploy. The shop&apos;s hub and worker run as
            processes on one Postgres and RabbitMQ, and the recorder takes the steps trax deploy takes on Kubernetes, in its order: the new
            version run once to migrate and once to drain, the new hub and worker started beside the old ones, requests sent to a hub only
            once it answers its health check, the old ones stopped, and the drain ended. Both versions are the same build. Customers placed an
            order every 4 seconds and the catalogue was asked for every 0.2 seconds; the job is one of those orders, packed by the old worker.
            About {Math.round(story.duration / 1000)} seconds are shown in {STORY_MS / 1000}, the quiet stretches shortened most.
          </>
        ) : (
          <>
            Recorded with trax deploy on Kubernetes (k3s) and the DistributedWorkers sample, with a request to the app every 0.2 seconds.
            About {Math.round(story.duration / 1000)} seconds are shown in {STORY_MS / 1000}, the quiet stretches shortened most.
          </>
        )}
      </p>
    </div>
  );
}

function Pill({ on, onClick, children }: { on: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      onClick={onClick}
      aria-pressed={on}
      className={`rounded-md border px-3 py-1.5 text-sm transition-colors ${on ? "border-accent bg-accent/10 text-accent-bright" : "border-border bg-bg-primary text-text-secondary hover:border-accent/60"}`}
    >
      {children}
    </button>
  );
}

/** The deploy's steps, each lit from the moment the recording shows it start, with a line under the current one. */
function Steps({ story, at, onSeek }: { story: Story; at: number; onSeek: (t: number) => void }) {
  const current = stepAt(story, at);
  return (
    <div className="border-t border-border px-3 py-2.5">
      <ol className="flex flex-wrap gap-1.5" aria-label="The deploy's steps">
        {story.steps.map((step, i) => {
          const state = i < current ? "done" : i === current ? "now" : "ahead";
          const color = isBad(step.key) ? HUE.redSoft : HUE.green;
          return (
            <li key={step.key}>
              <button
                onClick={() => onSeek(step.at)}
                className="flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs transition-colors duration-300 hover:brightness-125"
                style={
                  state === "ahead"
                    ? { borderColor: NEUTRAL.line, color: NEUTRAL.muted }
                    : { borderColor: alpha(color, state === "now" ? 80 : 40), color, background: state === "now" ? alpha(color, 14) : undefined }
                }
              >
                <span className="font-mono text-[10px] opacity-70">{i + 1}</span>
                {step.label}
              </button>
            </li>
          );
        })}
      </ol>
      <p className="mt-1.5 min-h-[1.5em] text-xs text-text-secondary">{current >= 0 ? story.steps[current].line : ""}</p>
    </div>
  );
}

const isBad = (key: string) => key === "never" || key === "back";

/** The steps' numbers over the timeline, with steps too close to tell apart sharing one label ("5,6"). */
function numbers(story: Story): { at: number; text: string; bad: boolean }[] {
  const out: { at: number; text: string; bad: boolean }[] = [];
  story.steps.forEach((step, i) => {
    const last = out[out.length - 1];
    if (last && step.at - last.at < STORY_MS * 0.03) {
      last.text += `,${i + 1}`;
      last.bad ||= isBad(step.key);
    } else out.push({ at: step.at, text: String(i + 1), bad: isBad(step.key) });
  });
  return out;
}
const pct = (t: number) => `${(Math.max(0, Math.min(STORY_MS, t)) / STORY_MS) * 100}%`;

/** The terminal and the timeline, side by side on a wide screen and one above the other on a narrow one. */
function Picture({
  story,
  at,
  labels,
  compact,
  onSeek,
}: {
  story: Story;
  at: number;
  labels: (typeof LABELS)[keyof typeof LABELS];
  compact: boolean;
  onSeek: (t: number) => void;
}) {
  return (
    <div className={`grid gap-4 p-3 ${compact ? "" : "grid-cols-[minmax(0,5fr)_minmax(0,7fr)]"}`}>
      <Terminal story={story} at={at} />
      <Timeline story={story} at={at} labels={labels} compact={compact} onSeek={onSeek} />
    </div>
  );
}

/** What trax printed, up to this moment of the recording. The simulated story has no terminal to show. */
function Terminal({ story, at }: { story: Story; at: number }) {
  const lines = useMemo(() => story.terminal.lines.map((l) => ({ at: storyTimeOf(story, l.t), text: l.text })), [story]);
  const printed = lines.filter((l) => l.at <= at).slice(-10);
  return (
    <div className="flex min-h-[15rem] min-w-0 flex-col rounded-md border border-border bg-bg-primary font-mono text-[11.5px] leading-[1.7]">
      <p className="border-b border-border px-3 py-1.5 text-text-primary">{story.terminal.title}</p>
      {story.simulated ? (
        <p className="px-3 py-2 text-text-muted">Not recorded on AWS, so there is no output to show.</p>
      ) : (
        <ol className="flex flex-1 flex-col justify-end px-3 py-2">
          {printed.map((l, i) => (
            <li
              key={`${l.at}-${l.text}`}
              title={l.text}
              className={`truncate ${i === printed.length - 1 ? "text-text-primary" : "text-text-secondary"}`}
            >
              {l.text}
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}

interface Span {
  from: number;
  to: number;
  color: string;
  text?: string;
  dashed?: boolean;
}

/** One row of the timeline: its name, and its spans drawn up to this moment. */
function Row({ name, spans, at, marks = [], after }: { name: string; spans: Span[]; at: number; marks?: number[]; after?: { at: number; text: string } }) {
  return (
    <>
      <span className="self-center truncate text-xs text-text-secondary">{name}</span>
      <div className="relative h-7">
        {spans.map((s, i) => {
          if (s.from >= at) return null;
          const to = Math.min(s.to, at);
          return (
            <div
              key={i}
              className="absolute inset-y-0 overflow-hidden rounded-[4px] border"
              style={{
                left: pct(s.from),
                width: `calc(${pct(to)} - ${pct(s.from)})`,
                background: alpha(s.color, s.dashed ? 8 : 20),
                borderColor: alpha(s.color, 70),
                borderStyle: s.dashed ? "dashed" : "solid",
              }}
            >
              {s.text && (
                <span className="absolute left-2 top-1/2 -translate-y-1/2 whitespace-nowrap text-[11px]" style={{ color: s.color }}>
                  {s.text}
                </span>
              )}
            </div>
          );
        })}
        {marks
          .filter((m) => m < at)
          .map((m) => (
            // Under the bar's label, not through it: a short tick on the bar's bottom edge for each crash.
            <span key={m} className="absolute bottom-0 h-1.5 w-0.5 rounded-t" style={{ left: pct(m), background: HUE.redSoft }} />
          ))}
        {after && after.at < at && (
          <span className="absolute top-1/2 ml-2 -translate-y-1/2 whitespace-nowrap text-[11px] text-text-muted" style={{ left: pct(after.at) }}>
            {after.text}
          </span>
        )}
      </div>
    </>
  );
}

/**
 * The old version, the new one, the job and the deploy's wait for it, and every request, on one clock. The old version
 * is blue and the new one green, the colours a blue/green release is named for; requests stay neutral so green means
 * only the new version.
 */
function Timeline({
  story,
  at,
  labels,
  compact,
  onSeek,
}: {
  story: Story;
  at: number;
  labels: (typeof LABELS)[keyof typeof LABELS];
  compact: boolean;
  onSeek: (t: number) => void;
}) {
  // A press or a drag anywhere over the rows moves the clock there; the arrow keys step it while the timeline has focus.
  const seekTo = (e: React.PointerEvent<HTMLDivElement>) => {
    const box = e.currentTarget.getBoundingClientRect();
    onSeek(((e.clientX - box.left) / Math.max(1, box.width)) * STORY_MS);
  };
  const health = useMemo(() => healthOf(story), [story]);
  const broken = story.kind === "broken";
  const v1: Span[] = broken
    ? [{ from: 0, to: STORY_MS, color: HUE.blue, text: "serving" }]
    : [
        { from: 0, to: story.v1.readyUntil, color: HUE.blue, text: "serving" },
        { from: story.v1.readyUntil, to: story.v1.goneAt ?? STORY_MS, color: NEUTRAL.muted, text: "stopping" },
      ];
  const v2: Span[] = broken
    ? [{ from: story.v2.from, to: story.v2.goneAt ?? STORY_MS, color: HUE.redSoft, text: "never gets ready", dashed: true }]
    : [
        { from: story.v2.from, to: story.v2.readyAt ?? STORY_MS, color: HUE.green, text: "starting", dashed: true },
        ...(story.v2.readyAt != null ? [{ from: story.v2.readyAt, to: STORY_MS, color: HUE.green, text: "serving" }] : []),
      ];
  return (
    <div className="relative min-w-0">
      <div className={`grid items-stretch gap-x-3 gap-y-2 ${compact ? "grid-cols-[4.5rem_minmax(0,1fr)]" : "grid-cols-[6.5rem_minmax(0,1fr)]"}`}>
        <span />
        <div className="relative h-4">
          {numbers(story).map((group) => (
            <span
              key={group.at}
              className="absolute -translate-x-1/2 whitespace-nowrap font-mono text-[10px] transition-opacity"
              style={{ left: pct(group.at), color: group.bad ? HUE.redSoft : NEUTRAL.muted, opacity: group.at <= at ? 1 : 0.35 }}
            >
              {group.text}
            </span>
          ))}
        </div>
        <Row name={`v1, ${labels.copy}`} spans={v1} at={at} />
        <Row
          name={`v2, ${labels.copy}`}
          spans={v2}
          at={at}
          marks={story.v2.crashes}
          after={broken && story.v2.goneAt != null ? { at: story.v2.goneAt, text: "rolled back" } : undefined}
        />
        {story.job && <Row name={labels.job} spans={[{ from: story.job.from, to: story.job.to, color: HUE.amber, text: "in progress" }]} at={at} />}
        {story.waiting && (
          <Row
            name={story.source === "runner" ? "the release" : "the deploy"}
            spans={[{ from: story.waiting.from, to: story.waiting.to, color: HUE.violet, text: story.job ? "waits for the job" : "drains", dashed: true }]}
            at={at}
          />
        )}
        <span className="self-center text-xs text-text-secondary">requests</span>
        <div className="relative h-7">
          {health.length === 0 ? (
            <span className="absolute left-0 top-1/2 -translate-y-1/2 text-[11px] text-text-muted">not measured</span>
          ) : (
            health
              .filter((h) => h.from < at)
              .map((h) => (
                <span
                  key={h.from}
                  className="absolute inset-y-2"
                  style={{ left: pct(h.from), width: `calc(${pct(Math.min(h.to, at))} - ${pct(h.from)} + 1.5px)`, background: h.failed ? HUE.redSoft : alpha(NEUTRAL.muted, 60) }}
                />
              ))
          )}
        </div>
      </div>
      {/* The steps' guides and the playhead, over the rows only. */}
      <div
        role="slider"
        tabIndex={0}
        aria-label="Where the release is"
        aria-valuemin={0}
        aria-valuemax={Math.round(STORY_MS / 1000)}
        aria-valuenow={Math.round(at / 1000)}
        aria-valuetext={`${Math.round(story.recordedAt(at) / 1000)} seconds into the recorded release`}
        className={`absolute inset-y-0 right-0 cursor-col-resize touch-none rounded outline-none focus-visible:ring-1 focus-visible:ring-accent ${compact ? "left-[5.25rem]" : "left-[7.25rem]"}`}
        onPointerDown={(e) => {
          e.currentTarget.setPointerCapture(e.pointerId);
          seekTo(e);
        }}
        onPointerMove={(e) => {
          if (e.currentTarget.hasPointerCapture(e.pointerId)) seekTo(e);
        }}
        onKeyDown={(e) => {
          const by = e.key === "ArrowRight" ? 1 : e.key === "ArrowLeft" ? -1 : 0;
          if (!by) return;
          e.preventDefault();
          onSeek(at + by * (STORY_MS / 48));
        }}
      >
        {story.steps.map((step) => (
          <span key={step.key} className="pointer-events-none absolute bottom-0 top-5 border-l border-dashed" style={{ left: pct(step.at), borderColor: NEUTRAL.line }} />
        ))}
        {at < STORY_MS && (
          <span className="pointer-events-none absolute inset-y-0 w-px bg-accent" style={{ left: pct(at) }}>
            <span className="absolute -left-[5px] -top-1 h-2.5 w-2.5 rounded-full bg-accent" />
          </span>
        )}
      </div>
    </div>
  );
}
