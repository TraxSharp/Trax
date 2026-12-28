// What one change costs in the book's shop, made to both versions from the same starting point, read off
// src/data/one-change.json. Trax.Docs/tools/figures/draw.py writes that file from the patches in
// Trax.Docs/tools/figures/changes/, when it draws the docs figure one-change.svg, so the page and the figure agree.

export interface Cost {
  added: number;
  removed: number;
  files: number;
}

/** What one side's change reads and writes beyond its lines. */
export interface Detail {
  /** Tokens added and removed by hand, cut by draw.py's own rule (no model's tokenizer). */
  tokens: { added: number; removed: number };
  /** The files touched plus the hand-written files they name, as the shop was before the change. */
  toRead: { files: number; lines: number; tokens: number };
}

export interface Change {
  folder: string;
  change: string;
  /** Why Trax costs more, where it does; empty where it does not. */
  note: string;
  plain: Cost;
  trax: Cost;
  /** What a command wrote for the Trax side: counted on neither side. */
  generated: { lines: number; files: number };
  detail: { plain: Detail; trax: Detail };
}

export interface OneChange {
  generator: string;
  changes: Change[];
}

/** Lines added and removed, the length of a change's bar. */
export const changedOf = (cost: Cost) => cost.added + cost.removed;

/** Tokens added and removed. */
export const tokensOf = (d: Detail) => d.tokens.added + d.tokens.removed;

/** The longest bar on either side, which every bar is drawn against. */
export const longestChangeOf = (c: OneChange) =>
  Math.max(...c.changes.flatMap((x) => [changedOf(x.plain), changedOf(x.trax)]));

/** Where a change's patches are read on GitHub. */
export const patchesOf = (x: Change) =>
  `https://github.com/TraxSharp/Trax/tree/main/Trax.Docs/tools/figures/changes/${x.folder}`;
