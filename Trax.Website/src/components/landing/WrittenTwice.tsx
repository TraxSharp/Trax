"use client";

import { useRef, useState } from "react";
import data from "@/data/written-twice.json";
import { HUE, alpha } from "@/lib/hue";
import { generatedOf, linesOf, longestOf, n, shortPath, sourceOf, totalOf, type Side, type WrittenTwice as Data } from "@/lib/written-twice";
import { useOnScreen } from "./useOnScreen";

const w = data as Data;
const longest = longestOf(w);
const PLAIN = HUE.grey;
const TRAX = HUE.green;

// One bar: empty until the chart is first on screen, then grown to its share of the longest bar. Under reduced motion
// it is drawn at its size straight away.
function Bar({ lines, hue, grown }: { lines: number; hue: string; grown: boolean }) {
  const share = Math.max((lines / longest) * 100, 1.5);
  return (
    <div className="flex min-w-0 items-center gap-3">
      <div
        className="h-4 shrink-0 rounded-sm border transition-[width] duration-700 ease-out motion-reduce:transition-none"
        style={{ width: grown ? `${share * 0.8}%` : "0%", background: alpha(hue, 40), borderColor: hue }}
      />
      <span className="font-mono text-sm text-text-primary tabular-nums">{n(lines)}</span>
    </div>
  );
}

function Files({ side, label }: { side: Side; label: string }) {
  return (
    <div className="min-w-0">
      <div className="text-xs font-semibold uppercase tracking-wide text-text-muted">{label}</div>
      {side.files.length === 0 ? (
        <p className="mt-2 text-sm text-text-secondary">Nothing. Trax writes it from the scenarios.</p>
      ) : (
        <ul className="mt-2 space-y-1">
          {side.files.map((f) => (
            <li key={f.path} className="flex items-baseline justify-between gap-4 text-sm">
              <a
                href={sourceOf(f)}
                title={shortPath(f.path)}
                className="min-w-0 truncate font-mono text-xs text-text-secondary hover:text-accent"
              >
                <span className="sm:hidden">{f.path.split("/").pop()}</span>
                <span className="hidden sm:inline">{shortPath(f.path)}</span>
                {f.part && <span className="font-sans text-text-muted">, {f.part}</span>}
              </a>
              <span className="shrink-0 font-mono text-xs text-text-muted tabular-nums">{n(f.lines)}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

export default function WrittenTwice() {
  const chart = useRef<HTMLDivElement>(null);
  const [grown, setGrown] = useState(false);
  const [open, setOpen] = useState<number | null>(null);
  useOnScreen(chart, () => setGrown(true));

  return (
    <div ref={chart} className="rounded-lg border border-border bg-bg-secondary p-4 sm:p-6">
      <div className="hidden gap-6 pb-3 text-sm font-semibold sm:grid sm:grid-cols-[13rem_minmax(0,1fr)_minmax(0,1fr)]">
        <span />
        <span className="text-text-primary">Plain ASP.NET Core</span>
        <span className="text-accent">With Trax</span>
      </div>
      <ul className="divide-y divide-border border-y border-border">
        {w.rows.map((row, i) => {
          const isOpen = open === i;
          return (
            <li key={row.job}>
              <button
                type="button"
                aria-expanded={isOpen}
                onClick={() => setOpen(isOpen ? null : i)}
                className="grid w-full gap-x-6 gap-y-2 py-3 text-left hover:bg-bg-tertiary sm:grid-cols-[13rem_minmax(0,1fr)_minmax(0,1fr)]"
              >
                <span>
                  <span className="flex items-center gap-2 text-text-primary">
                    <span aria-hidden="true" className={`text-text-muted transition-transform ${isOpen ? "rotate-90" : ""}`}>
                      &rsaquo;
                    </span>
                    {row.job}
                  </span>
                  <span className="block pl-4 text-xs text-text-muted">{row.covers}</span>
                </span>
                <span className="min-w-0">
                  <span className="text-xs text-text-muted sm:hidden">Plain ASP.NET Core</span>
                  <Bar lines={linesOf(row.plain)} hue={PLAIN} grown={grown} />
                  <span className="block text-xs text-text-muted">{row.plain.note}</span>
                </span>
                <span className="min-w-0">
                  <span className="text-xs text-accent sm:hidden">With Trax</span>
                  {linesOf(row.trax) > 0 ? (
                    <>
                      <Bar lines={linesOf(row.trax)} hue={TRAX} grown={grown} />
                      <span className="block text-xs text-text-muted">{row.trax.note}</span>
                    </>
                  ) : (
                    <span className="block text-sm text-text-secondary">{row.trax.note}</span>
                  )}
                </span>
              </button>
              {isOpen && (
                <div className="grid gap-6 pb-4 sm:grid-cols-[13rem_minmax(0,1fr)_minmax(0,1fr)]">
                  <span className="hidden sm:block" />
                  <Files side={row.plain} label="Plain ASP.NET Core" />
                  <Files side={row.trax} label="With Trax" />
                </div>
              )}
            </li>
          );
        })}
      </ul>
      <div className="grid gap-6 pt-4 sm:grid-cols-[13rem_minmax(0,1fr)_minmax(0,1fr)]">
        <span className="text-text-primary">Lines written</span>
        <span>
          <span className="block text-xs text-text-muted sm:hidden">Plain ASP.NET Core</span>
          <span className="font-mono text-2xl text-text-primary tabular-nums">{n(totalOf(w, "plain"))}</span>
        </span>
        <span>
          <span className="block text-xs text-accent sm:hidden">With Trax</span>
          <span className="font-mono text-2xl text-accent tabular-nums">{n(totalOf(w, "trax"))}</span>
        </span>
      </div>
      <p className="mt-4 text-xs text-text-muted">
        Counted like <code className="font-mono">wc -l</code>, blank lines and comments included on both sides. Trax also
        writes {n(generatedOf(w))} lines for you, the TypeScript client, its schema and the migration, counted on neither
        side. The plain side leaves out what Trax also does: {w.leftOut.join(", ")}, and more that its{" "}
        <a href={sourceOf({ path: "Trax.Samples/book/ShopfrontPlain/README.md", lines: 0 })} className="underline hover:text-accent">
          README
        </a>{" "}
        lists.
      </p>
    </div>
  );
}
