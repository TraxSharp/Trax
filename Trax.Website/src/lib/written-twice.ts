// The book's shop written twice, with Trax and by hand in plain ASP.NET Core, feature by feature, read off
// src/data/written-twice.json. Trax.Docs/tools/figures/draw.py writes that file from the files themselves, when it draws
// the docs figure with-and-without.svg, so the page and the figure give the same numbers.

export interface CountedFile {
  path: string;
  lines: number;
  /** Set when only part of the file is counted, saying which part. */
  part?: string;
}

export interface Side {
  note: string;
  files: CountedFile[];
}

export interface Row {
  job: string;
  covers: string;
  plain: Side;
  trax: Side;
}

export interface WrittenTwice {
  generator: string;
  rows: Row[];
  /** What a command writes for the Trax side (the TypeScript client, the migration): counted on neither side. */
  generated: CountedFile[];
  leftOut: string[];
}

export const linesOf = (side: Side) => side.files.reduce((n, f) => n + f.lines, 0);

export const totalOf = (w: WrittenTwice, side: "plain" | "trax") => w.rows.reduce((n, r) => n + linesOf(r[side]), 0);

export const generatedOf = (w: WrittenTwice) => w.generated.reduce((n, f) => n + f.lines, 0);

/** The longest bar on either side, which every bar is drawn against. */
export const longestOf = (w: WrittenTwice) => Math.max(...w.rows.flatMap((r) => [linesOf(r.plain), linesOf(r.trax)]));

/** Where a counted file is read on GitHub. */
export const sourceOf = (f: CountedFile) => `https://github.com/TraxSharp/Trax/blob/main/${f.path}`;

/** A file's path as the page shows it: from the folder that tells the two sides apart, not from the repository root. */
export function shortPath(path: string): string {
  for (const root of ["Trax.Samples/book/Shopfront/", "Trax.Samples/book/ShopfrontPlain/"])
    if (path.startsWith(root)) return path.slice(root.length);
  return path;
}

/** Lines as the page writes them: 1,024. */
export const n = (x: number) => x.toLocaleString("en-US");
