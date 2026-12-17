"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import ReplayToolbar, { PrimaryButton, ToolButton } from "./ReplayToolbar";
import { replayNow } from "@/lib/replay-pace";
import data from "@/data/live-recordings.json";
import { durationOf, outsiderAt, pushedAt, sentAt, type Line, type LiveRecordings } from "@/lib/live-replay";

// One checkout followed on two screens, and another customer turned away, recorded from the shop in the test runner
// (Trax.Samples/book/ShopfrontRecordings). Re-record when the checkout or its access rules change.
const recordings = data as unknown as LiveRecordings;
const scenario = recordings.scenarios?.[0];

const TONE: Record<Line["tone"], string> = {
  sent: "text-text-primary",
  received: "text-accent",
  refused: "text-derail",
};

export default function LiveReplay() {
  const [now, setNow] = useState(-1);
  const [playing, setPlaying] = useState(false);
  const base = useRef(0);
  const duration = scenario ? durationOf(scenario) : 0;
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

  if (!scenario) return null;
  const columns: { title: string; note: string; lines: Line[] }[] = [
    { title: "Her laptop", note: "what she does", lines: sentAt(scenario, now) },
    { title: "Her laptop", note: "what the shop pushes back", lines: pushedAt(scenario, "laptop", now) },
    { title: "Her phone", note: "following the same checkout", lines: pushedAt(scenario, "phone", now) },
    { title: "Another customer", note: "signed in, with her checkout's id", lines: outsiderAt(scenario, now) },
  ];

  return (
    <div className="flex flex-col gap-4">
      <ReplayToolbar caption={null} hint={`${scenario.caption} Run it.`}>
        <PrimaryButton onClick={run} disabled={active}>
          Run
        </PrimaryButton>
        <ToolButton
          onClick={() => {
            setPlaying(false);
            setNow(-1);
          }}
          disabled={!playing}
        >
          Reset
        </ToolButton>
      </ReplayToolbar>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        {columns.map((c) => (
          <div key={`${c.title}-${c.note}`} className="min-h-48 rounded-lg border border-border bg-bg-secondary p-3">
            <p className="text-sm font-medium text-text-primary">{c.title}</p>
            <p className="text-xs text-text-muted">{c.note}</p>
            <ol className="mt-3 space-y-1.5 text-sm">
              {c.lines.map((l) => (
                <li key={`${l.t}-${l.text}`} className={TONE[l.tone]}>
                  {l.text}
                </li>
              ))}
            </ol>
          </div>
        ))}
      </div>
    </div>
  );
}
