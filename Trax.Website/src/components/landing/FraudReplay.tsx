"use client";

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import ReplayToolbar, { PrimaryButton, ToolButton, ToolSelect } from "./ReplayToolbar";
import { replayNow } from "@/lib/replay-pace";
import data from "@/data/fraud-recordings.json";
import {
  CANDIDATE_FROM,
  LIVE_FROM,
  decidedAt,
  durationOf,
  endedAt,
  held,
  money,
  stepsAt,
  type FraudRecordings,
  type FraudScenario,
  type StepState,
} from "@/lib/fraud-replay";

// Three first orders placed in the shop, each through the real checkout, recorded in the test runner
// (Trax.Samples/book/ShopfrontRecordings). Re-record when the rules or the order workflow change.
const recordings = data as unknown as FraudRecordings;
const scenarios: FraudScenario[] = Array.isArray(recordings.scenarios) ? recordings.scenarios : [];

const BOX: Record<StepState, string> = {
  idle: "border-border text-text-muted",
  running: "border-signal text-signal",
  done: "border-accent/70 text-accent",
  failed: "border-derail text-derail",
};

export default function FraudReplay() {
  const [key, setKey] = useState(scenarios[1]?.key ?? scenarios[0]?.key ?? "");
  const [playing, setPlaying] = useState(false);
  const [elapsed, setElapsed] = useState(-1);
  const base = useRef(0);

  const scenario = scenarios.find((s) => s.key === key);
  const duration = scenario ? durationOf(scenario) : 0;
  const active = playing && elapsed < duration;

  useEffect(() => {
    if (!active) return;
    const timer = setInterval(() => setElapsed(Math.min(replayNow() - base.current, duration)), 50);
    return () => clearInterval(timer);
  }, [active, duration]);

  const run = useCallback(() => {
    base.current = replayNow();
    setElapsed(0);
    setPlaying(true);
  }, []);

  const reset = () => {
    setPlaying(false);
    setElapsed(-1);
  };

  const steps = useMemo(() => (scenario ? stepsAt(scenario, elapsed) : []), [scenario, elapsed]);
  const decided = scenario != null && decidedAt(scenario, elapsed);
  const ended = scenario ? endedAt(scenario, elapsed) : null;

  if (!scenario) return null;
  const d = scenario.decision;
  const caption = ended
    ? ended === "Placed"
      ? "The order is placed. The two rules' answers are stored with the run."
      : "The order is refused. Nothing was reserved and the card was not charged."
    : decided
      ? held(scenario)
        ? "The live rule says hold, so the order goes to the refusal."
        : "The live rule says go ahead, so the order carries on."
      : null;

  return (
    <div className="flex flex-col gap-4">
      <ReplayToolbar caption={caption} hint={`${scenario.caption} Place the order to watch it.`}>
        <ToolSelect
          label="Order"
          value={key}
          onChange={(e) => {
            setKey(e.target.value);
            reset();
          }}
        >
          {scenarios.map((s) => (
            <option key={s.key} value={s.key}>
              {s.title}
            </option>
          ))}
        </ToolSelect>
        <PrimaryButton onClick={run} disabled={active}>
          Place order
        </PrimaryButton>
        <ToolButton onClick={reset} disabled={!playing}>
          Reset
        </ToolButton>
      </ReplayToolbar>

      <div className="grid gap-4 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        <div className="rounded-lg border border-border bg-bg-secondary p-4">
          <p className="text-xs font-medium uppercase tracking-wide text-text-muted">Placing the order</p>
          <p className="mt-1 text-sm text-text-secondary">
            {scenario.cart.lines.map((l) => `${l.quantity} × ${l.name}`).join(", ")}, {money(scenario.cart.total)}, a
            first order
          </p>
          <ol className="mt-4 flex flex-col gap-2 sm:flex-row">
            {steps.map((s) => (
              <li key={s.key} className={`flex-1 rounded-md border px-3 py-2 text-sm transition-colors ${BOX[s.state]}`}>
                {s.label}
              </li>
            ))}
          </ol>
          <p className="mt-4 text-sm text-text-muted">
            {ended ? `The checkout ended ${ended === "Placed" ? "placed" : "failed"}.` : " "}
          </p>
        </div>

        <div className="rounded-lg border border-border bg-bg-secondary p-4 text-sm">
          <p className="text-xs font-medium uppercase tracking-wide text-text-muted">The fraud check</p>
          <Rule
            name="Live rule"
            rule={`Holds a first order of $${LIVE_FROM} or more.`}
            answer={decided ? (d.live >= 0.5 ? "hold" : "go ahead") : null}
            note="Decides what happens to the order."
          />
          <Rule
            name="Candidate rule"
            rule={`Holds a first order of $${CANDIDATE_FROM} or more.`}
            answer={decided ? (d.candidate >= 0.5 ? "hold" : "go ahead") : null}
            note="Asked beside it. Changes nothing."
          />
          <p className={`mt-4 ${decided ? (d.agrees ? "text-text-secondary" : "text-signal") : "text-text-muted"}`}>
            {decided
              ? d.agrees
                ? "They agree."
                : "They disagree. The disagreement is stored, for whoever decides whether the stricter rule goes live."
                : "Waiting for the check."}
          </p>
        </div>
      </div>
    </div>
  );
}

function Rule({ name, rule, answer, note }: { name: string; rule: string; answer: string | null; note: string }) {
  return (
    <div className="mt-3 flex items-baseline justify-between gap-3 border-t border-border pt-3">
      <div>
        <p className="text-text-primary">{name}</p>
        <p className="text-text-muted">{rule}</p>
        <p className="text-text-muted">{note}</p>
      </div>
      <span className={`shrink-0 font-medium ${answer == null ? "text-text-muted" : answer === "hold" ? "text-derail" : "text-accent"}`}>
        {answer ?? "…"}
      </span>
    </div>
  );
}
