"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import ReplayToolbar, { PrimaryButton, ToolButton } from "./ReplayToolbar";
import { replayNow } from "@/lib/replay-pace";
import data from "@/data/fulfilment-recordings.json";
import {
  COLUMNS,
  LABELS,
  captionAt,
  cellAt,
  durationOf,
  labelsAt,
  waitCutAt,
  workerAt,
  type CellState,
  type FulfilmentRecording,
} from "@/lib/fulfilment-replay";

// One order's fulfilment, recorded in the test runner (Trax.Samples/book/ShopfrontRecordings) with the worker as a
// process of its own, killed while it packed. Re-record when the fulfilment workflow changes.
const recording = data as unknown as FulfilmentRecording;

const CELL: Record<CellState, string> = {
  idle: "border-border text-text-muted",
  running: "border-signal text-signal",
  done: "border-accent/70 text-accent",
  interrupted: "border-derail text-derail",
  skipped: "border-dashed border-border text-text-muted",
};

const NOTE: Partial<Record<CellState, string>> = {
  running: "running",
  interrupted: "cut short",
  skipped: "kept, not run again",
};

export default function FulfilmentReplay() {
  const [now, setNow] = useState(-1);
  const [playing, setPlaying] = useState(false);
  const base = useRef(0);
  const duration = durationOf(recording);
  const active = playing && now < duration;

  useEffect(() => {
    if (!active) return;
    const timer = setInterval(() => setNow(Math.min(replayNow() - base.current, duration)), 50);
    return () => clearInterval(timer);
  }, [active, duration]);

  const run = useCallback(() => {
    base.current = replayNow();
    setNow(0);
    setPlaying(true);
  }, []);

  const reset = () => {
    setPlaying(false);
    setNow(-1);
  };

  const worker = playing ? workerAt(recording, now) : null;
  const cut = waitCutAt(recording, now);

  return (
    <div className="flex flex-col gap-4">
      <ReplayToolbar
        caption={playing ? captionAt(recording, now) : null}
        hint="A customer orders one mug. The worker that fulfils it is killed while it packs. Run it."
      >
        <PrimaryButton onClick={run} disabled={active}>
          Run
        </PrimaryButton>
        <ToolButton onClick={reset} disabled={!playing}>
          Reset
        </ToolButton>
        <span className="flex items-center gap-4 text-xs text-text-muted sm:ml-auto">
          <span>
            Worker:{" "}
            <span className={worker === "killed" ? "text-derail" : worker ? "text-accent" : ""}>{worker ?? "not started"}</span>
          </span>
          <span>
            Labels bought: <span className="font-mono text-text-primary">{playing ? labelsAt(recording, now) : 0}</span>
          </span>
        </span>
      </ReplayToolbar>

      <div className="rounded-lg border border-border bg-bg-secondary p-4">
        {[1, 2].map((r) => (
          <div key={r} className="mt-3 first:mt-0">
            <p className="mb-1.5 text-xs font-medium text-text-secondary">{r === 1 ? "The first run" : "The resumed run"}</p>
            <ol className="grid grid-cols-2 gap-1.5 sm:grid-cols-5">
              {COLUMNS.map((step) => {
                const state = cellAt(recording, r, step, now);
                return (
                  <li key={step} className={`rounded-md border px-3 py-2 text-sm transition-colors ${CELL[state]}`}>
                    {LABELS[step]}
                    <span className="block text-[11px] opacity-80">{NOTE[state] ?? " "}</span>
                  </li>
                );
              })}
            </ol>
          </div>
        ))}
        <p className="mt-4 text-xs text-text-muted">
          {cut > 0
            ? `The ${Math.round(cut / 1000)} seconds the hub waited before giving up on the run are cut from the replay.`
            : " "}
        </p>
      </div>
    </div>
  );
}
