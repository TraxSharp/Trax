import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// A test that waits a fixed real time and then asserts that nothing more happened proves only that nothing happened in
// that window: on a loaded runner the extra message lands after it, and the test still passes. A test drives time with
// vi.useFakeTimers() and runs the timers out (vi.runAllTimersAsync()) instead, or waits for a condition (vi.waitFor).
// The C# folders hold the same rule with NoFixedTaskDelayTests.
//
// Every setTimeout in a test file, or in a helper under a testing/ folder, has a delay of 0 or carries a comment saying
// why it must wait in real time: `// real wait: <why>` on its line or the one above.

const self = fileURLToPath(import.meta.url);
const root = path.resolve(path.dirname(self), '..');

function files(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) return entry.name === 'node_modules' || entry.name === 'dist' ? [] : files(full);
    const test = /\.test\.(ts|tsx|mjs)$/.test(entry.name);
    const helper = /\.(ts|tsx|mjs)$/.test(entry.name) && full.split(path.sep).includes('testing');
    // This file plants the calls it looks for.
    return (test || helper) && full !== self ? [full] : [];
  });
}

// The delay argument of the call whose '(' is at `open`: the text after its last top-level comma, or '' for none.
function delayOf(text: string, open: number): string {
  let depth = 0;
  let lastComma = -1;
  for (let i = open; i < text.length; i++) {
    const c = text[i];
    if (c === '(' || c === '[' || c === '{') depth++;
    else if (c === ')' || c === ']' || c === '}') {
      depth--;
      if (depth === 0) return lastComma < 0 ? '' : text.slice(lastComma + 1, i).trim();
    } else if (c === ',' && depth === 1) lastComma = i;
  }
  return '';
}

/** The lines (from 1) of `text` holding a setTimeout with a delay that is not 0 and no `real wait:` reason. */
function fixedDelays(text: string): number[] {
  const lines = text.split('\n');
  const found: number[] = [];
  for (const match of text.matchAll(/\bsetTimeout\s*\(/g)) {
    const at = match.index ?? 0;
    const delay = delayOf(text, at + match[0].length - 1);
    if (delay === '0' || delay === '') continue;
    const line = text.slice(0, at).split('\n').length;
    const reason = /\/\/\s*real wait:/;
    if (reason.test(lines[line - 1]) || (line > 1 && reason.test(lines[line - 2]))) continue;
    found.push(line);
  }
  return found;
}

describe('the tests wait on no fixed real delay', () => {
  it('finds a fixed wait, and lets a zero delay and a reasoned one through', () => {
    const planted = [
      'await new Promise((resolve) => setTimeout(resolve, 20));',
      'setTimeout(() => close(), 0);',
      '// real wait: the socket library times its own reconnect',
      'await new Promise((resolve) => setTimeout(resolve, 5));',
      'const wait = (ms) => new Promise((r) => setTimeout(r, ms));',
    ].join('\n');

    expect(fixedDelays(planted)).toEqual([1, 5]);
  });

  it('holds for every test file and testing helper in the package', () => {
    const offenders = ['src', 'tools'].flatMap((dir) =>
      files(path.join(root, dir)).flatMap((file) =>
        fixedDelays(readFileSync(file, 'utf8')).map((line) => `${path.relative(root, file)}:${line}`),
      ),
    );

    expect(offenders).toEqual([]);
  });
});
