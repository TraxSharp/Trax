"use client";

import { useRef, useState } from "react";
import data from "@/data/one-change.json";
import { HUE, alpha } from "@/lib/hue";
import { changedOf, longestChangeOf, patchesOf, tokensOf, type Cost, type Detail, type OneChange as Data } from "@/lib/one-change";
import { n } from "@/lib/written-twice";
import { useOnScreen } from "./useOnScreen";

const c = data as Data;
const longest = longestChangeOf(c);
const PLAIN = HUE.grey;
const TRAX = HUE.green;

// One side of one change: a bar for the lines added and removed, grown when the chart is first on screen, and the
// counts under it.
function Side({ cost, detail, hue, grown }: { cost: Cost; detail: Detail; hue: string; grown: boolean }) {
  const share = Math.max((changedOf(cost) / longest) * 100, 1.5);
  return (
    <span className="block min-w-0">
      <span className="flex items-center gap-3">
        <span
          className="h-4 shrink-0 rounded-sm border transition-[width] duration-700 ease-out motion-reduce:transition-none"
          style={{ width: grown ? `${share * 0.8}%` : "0%", background: alpha(hue, 40), borderColor: hue }}
        />
        <span className="font-mono text-sm text-text-primary tabular-nums">{n(changedOf(cost))}</span>
      </span>
      <span className="block font-mono text-xs text-text-muted tabular-nums">
        +{n(cost.added)} -{n(cost.removed)}, {cost.files} files
      </span>
      <span className="block font-mono text-xs text-text-muted tabular-nums">
        {n(tokensOf(detail))} tokens, read {detail.toRead.files} files
      </span>
    </span>
  );
}

export default function OneChange() {
  const chart = useRef<HTMLDivElement>(null);
  const [grown, setGrown] = useState(false);
  useOnScreen(chart, () => setGrown(true));

  return (
    <div ref={chart} className="mt-8 rounded-lg border border-border bg-bg-secondary p-4 sm:p-6">
      <h3 className="text-lg font-semibold text-text-primary">What one change costs</h3>
      <p className="mt-2 text-sm text-text-secondary">
        Four changes, each made to both shops from the same starting point. Every number is counted from the change
        itself: the lines added and removed by hand and the files they are in, then the tokens those lines change and
        the files read to find where the change goes.
      </p>
      <div className="mt-4 hidden gap-6 pb-3 text-sm font-semibold sm:grid sm:grid-cols-[13rem_minmax(0,1fr)_minmax(0,1fr)]">
        <span />
        <span className="text-text-primary">Plain ASP.NET Core</span>
        <span className="text-accent">With Trax</span>
      </div>
      <ul className="divide-y divide-border border-y border-border">
        {c.changes.map((x) => (
          <li key={x.folder} className="grid gap-x-6 gap-y-2 py-3 sm:grid-cols-[13rem_minmax(0,1fr)_minmax(0,1fr)]">
            <a href={patchesOf(x)} className="text-text-primary hover:text-accent">
              {x.change}
            </a>
            <span className="min-w-0">
              <span className="text-xs text-text-muted sm:hidden">Plain ASP.NET Core</span>
              <Side cost={x.plain} detail={x.detail.plain} hue={PLAIN} grown={grown} />
            </span>
            <span className="min-w-0">
              <span className="text-xs text-accent sm:hidden">With Trax</span>
              <Side cost={x.trax} detail={x.detail.trax} hue={TRAX} grown={grown} />
            </span>
            {x.note && <span className="text-xs text-text-muted sm:col-span-3">{x.note}</span>}
          </li>
        ))}
      </ul>
      <p className="mt-4 text-xs text-text-muted">
        What a command writes for Trax, the machine files, the TypeScript client and the tests&apos; C# client, is counted
        on neither side. Open a change to read both versions of it.
      </p>
    </div>
  );
}
