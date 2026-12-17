"use client";

import { useEffect, useRef, useState } from "react";
import { HUE, alpha } from "@/lib/hue";
import { feature, roles, scenario, sourceOf, type PreviewLine, type Role, type ScenarioLine } from "@/lib/one-scenario";
import { useOnScreen } from "./useOnScreen";

// The scenario is read a line at a time the first time it is on screen, then the five columns appear one after
// another. Under reduced motion everything is shown at once. After that a reader opens a column to see what it is.
const LINE_MS = 650;
const COLUMN_MS = 160;
const ALL = scenario.length + roles.length;

function Line({ line, lit, read }: { line: ScenarioLine; lit: boolean; read: boolean }) {
  const indent = line.text.startsWith("Scenario") ? "" : "pl-4";
  const [before, after] = line.marked ? line.text.split(line.marked) : [line.text, ""];
  return (
    <div
      className={`${indent} rounded px-1 transition-colors duration-300 ${lit ? "bg-bg-tertiary" : ""} ${
        read ? "text-text-primary" : "text-text-muted"
      }`}
    >
      {line.text.startsWith("Scenario") ? <span className="text-text-muted">{line.text}</span> : before}
      {line.marked && <span style={{ color: read ? HUE.amber : undefined }}>{line.marked}</span>}
      {line.marked && after}
    </div>
  );
}

const TONE: Record<NonNullable<PreviewLine["tone"]>, string> = {
  muted: "",
  refused: HUE.redSoft,
  passed: HUE.green,
  "dot-grey": HUE.grey,
  "dot-amber": HUE.amber,
  "dot-green": HUE.green,
};

function Preview({ line }: { line: PreviewLine }) {
  const colour = line.tone ? TONE[line.tone] : "";
  if (line.tone?.startsWith("dot-"))
    return (
      <span className="flex items-center gap-2 text-text-secondary">
        <span aria-hidden="true" className="h-2 w-2 shrink-0 rounded-full" style={{ background: colour }} />
        {line.text}
      </span>
    );
  return (
    <span
      className={`block ${line.tone === "muted" ? "text-text-muted" : "text-text-secondary"}`}
      style={colour ? { color: colour } : undefined}
    >
      {line.text}
    </span>
  );
}

function Panel({ role, id }: { role: Role; id?: string }) {
  const hue = HUE[role.hue];
  return (
    <div
      id={id}
      className="mt-4 rounded-lg border p-4 sm:p-6"
      style={{ borderColor: alpha(hue, 60), background: alpha(hue, 6) }}
    >
      <div className="text-xs font-semibold uppercase tracking-wide" style={{ color: hue }}>
        What Trax provides
      </div>
      <ul className="mt-2 max-w-4xl list-disc space-y-1.5 pl-5 text-text-secondary marker:text-text-muted">
        {role.provides.map((p) => (
          <li key={p}>{p}</li>
        ))}
      </ul>
      <div className="mt-5 grid gap-4 lg:grid-cols-2">
        {role.quotes.map((q) => (
          <figure key={q.label} className="min-w-0">
            <figcaption className="mb-1 text-xs text-text-muted">
              {q.label}{" "}
              <a href={sourceOf(q.source)} className="font-mono hover:text-accent">
                {q.source.split("/").pop()}
              </a>
            </figcaption>
            <pre className="overflow-x-auto rounded-md border border-border bg-bg-primary p-3 font-mono text-xs leading-relaxed text-text-primary">
              {q.lines.join("\n")}
            </pre>
          </figure>
        ))}
      </div>
      <a href={role.more.href} className="mt-4 inline-block text-sm font-medium text-accent hover:text-accent-hover">
        {role.more.label} &rarr;
      </a>
    </div>
  );
}

export default function OneScenario() {
  const root = useRef<HTMLDivElement>(null);
  // How far the reading has got: lines read, then columns shown. Everything until the page has looked.
  const [shown, setShown] = useState(ALL);
  const [playing, setPlaying] = useState(false);
  const [open, setOpen] = useState<string | null>(null);
  useOnScreen(root, () => {
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    setShown(0);
    setPlaying(true);
  });

  const reading = playing && shown < ALL;
  useEffect(() => {
    if (!reading) return;
    const timer = setTimeout(() => setShown((s) => s + 1), shown < scenario.length ? LINE_MS : COLUMN_MS);
    return () => clearTimeout(timer);
  }, [reading, shown]);

  const linesRead = Math.min(shown, scenario.length);
  const columns = Math.max(shown - scenario.length, 0);
  const opened = roles.find((r) => r.id === open);

  return (
    <div ref={root}>
      <div className="mx-auto max-w-2xl">
        <div className="mb-1 font-mono text-xs text-text-muted">{feature.label}</div>
        <div
          className="rounded-lg border p-4 font-mono text-sm leading-relaxed"
          style={{ borderColor: alpha(HUE.green, 60), background: alpha(HUE.green, 6) }}
        >
          {scenario.map((line, i) => (
            <Line key={line.text} line={line} read={i < linesRead} lit={reading && i === linesRead - 1} />
          ))}
        </div>
      </div>
      <div aria-hidden="true" className="mx-auto hidden h-6 w-px bg-border xl:block" />
      <div aria-hidden="true" className="mx-[8.33%] hidden h-px bg-border xl:block" />
      <ul className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-3 xl:mt-0 xl:grid-cols-6">
        {roles.map((role, i) => {
          const hue = HUE[role.hue];
          const isOpen = open === role.id;
          return (
            <li
              key={role.id}
              className={`flex flex-col transition-opacity duration-500 motion-reduce:transition-none ${i < columns ? "opacity-100" : "opacity-0"}`}
            >
              <span aria-hidden="true" className="mx-auto hidden h-6 w-px bg-border xl:block" />
              <button
                type="button"
                aria-expanded={isOpen}
                aria-controls={`for-${role.id}`}
                onClick={() => setOpen(isOpen ? null : role.id)}
                className="flex w-full flex-1 flex-col rounded-lg border p-3 text-left transition-colors"
                style={{ borderColor: alpha(hue, isOpen ? 90 : 50), background: alpha(hue, isOpen ? 14 : 6) }}
              >
                <span
                  className="self-start rounded-full border px-2.5 py-0.5 text-xs font-semibold uppercase tracking-wide"
                  style={{ color: hue, borderColor: alpha(hue, 70), background: alpha(hue, 16) }}
                >
                  {role.who}
                </span>
                <span className="mt-3 block w-full space-y-0.5 rounded-md border border-border bg-bg-primary px-3 py-2 text-xs leading-relaxed">
                  {role.preview.map((p) => (
                    <Preview key={p.text} line={p} />
                  ))}
                </span>
                <span className="mt-3 block flex-1 text-sm text-text-secondary">{role.caption}</span>
                <span className="mt-3 text-xs font-medium" style={{ color: hue }}>
                  {isOpen ? "Close" : "What it gets"} {isOpen ? "↑" : "↓"}
                </span>
              </button>
              {isOpen && (
                <div className="sm:hidden">
                  <Panel role={role} />
                </div>
              )}
            </li>
          );
        })}
      </ul>
      {opened && (
        <div className="hidden sm:block">
          <Panel role={opened} id={`for-${opened.id}`} />
        </div>
      )}
    </div>
  );
}
