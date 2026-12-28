import { describe, expect, it } from 'vitest';
import { enumerate, expandCorpus, readCorpus, serializeCorpus, type DifferentialSpec } from './differential';
import { SnapshotMachine } from './machine';
import type { MachineDefinition } from './types';

// A tiny machine with a guarded edge, to prove the `contexts` cross-product probes states x contexts the
// way a complex machine (e.g. a multi-step product wizard) needs — including unreachable (state, context) pairs that
// BFS + seeds never visit, which is where invalid-context / guard-failed divergences hide.
describe('differential enumerate: contexts cross-product', () => {
  const def: MachineDefinition<'A' | 'B', 'Go'> = {
    id: 'probe',
    version: 1,
    initialState: 'A',
    createInitialContext: () => ({ ok: false }),
    states: ['A', 'B'],
    transitions: [{ from: 'A', trigger: 'Go', to: 'B', guard: (ctx) => ctx.ok === true }],
    contextValidators: { B: (ctx) => (ctx.ok === true ? null : 'B requires ok') },
  };
  const machine = new SnapshotMachine(def);

  const spec: DifferentialSpec = {
    id: 'probe',
    version: 1,
    states: ['A', 'B'],
    triggers: ['Go'],
    differential: { contexts: [{ ok: true }, { ok: false }] },
  };

  it('crosses each declared context with every state, including unreachable pairs', () => {
    const corpus = enumerate(machine, spec);
    const givens = new Set(
      expandCorpus(corpus).map((c) => `${c.given.state}:${JSON.stringify(c.given.context)}`),
    );
    for (const g of ['A:{"ok":true}', 'A:{"ok":false}', 'B:{"ok":true}', 'B:{"ok":false}']) {
      expect(givens.has(g)).toBe(true);
    }
  });

  it('catches the guard branch at A (Go passes with ok, fails without)', () => {
    const corpus = enumerate(machine, spec);
    const outcomeAt = (ok: boolean) =>
      expandCorpus(corpus).find(
        (c) =>
          c.given.state === 'A' &&
          (c.given.context as { ok: boolean }).ok === ok &&
          c.when.trigger === 'Go',
      )?.expect;
    expect(outcomeAt(true)).toEqual({ outcome: 'transitioned', wire: expect.any(String) });
    expect(outcomeAt(false)).toEqual({ outcome: 'rejected', reason: 'GUARD_FAILED' });
  });
});

// A state seeded more than once: every seed is a start point the search expands, so a context only the second
// seed leads to is still reached. The IR writes one seed as the context itself and several as a list.
describe('differential enumerate: several seeds for one state', () => {
  const def: MachineDefinition<'A' | 'B' | 'C', 'Go'> = {
    id: 'seeds',
    version: 1,
    initialState: 'A',
    createInitialContext: () => ({}),
    states: ['A', 'B', 'C'],
    transitions: [{ from: 'B', trigger: 'Go', to: 'C', guard: (ctx) => ctx.ok === true }],
  };
  const machine = new SnapshotMachine(def);
  const base = { id: 'seeds', version: 1, states: ['A', 'B', 'C'], triggers: ['Go'] };

  const givens = (spec: DifferentialSpec) =>
    new Set(
      expandCorpus(enumerate(machine, spec)).map(
        (c) => `${c.given.state}:${JSON.stringify(c.given.context)}`,
      ),
    );

  it('expands every seed in a list, including what only a later one reaches', () => {
    const seen = givens({
      ...base,
      differential: { seeds: { B: [{ ok: false }, { ok: true }] } },
    });
    expect(seen.has('B:{"ok":false}')).toBe(true);
    expect(seen.has('B:{"ok":true}')).toBe(true);
    // C is reached only by firing Go from the second seed.
    expect(seen.has('C:{"ok":true}')).toBe(true);
  });

  it('reads a single seed written as the context itself', () => {
    const seen = givens({ ...base, differential: { seeds: { B: { ok: true } } } });
    expect(seen.has('C:{"ok":true}')).toBe(true);
  });
});

// Corpus format 2: a pair the IR has no edge for is written once and replayed from every given in its state; a pair
// with an edge keeps every case, since whether an edge takes it can depend on the context.
describe('differential corpus format 2', () => {
  const def: MachineDefinition<'A' | 'B', 'Go' | 'Stop'> = {
    id: 'fold',
    version: 1,
    initialState: 'A',
    createInitialContext: () => ({ ok: false }),
    states: ['A', 'B'],
    transitions: [{ from: 'A', trigger: 'Go', to: 'B', guard: (ctx) => ctx.ok === true }],
  };
  const machine = new SnapshotMachine(def);
  const spec: DifferentialSpec = {
    id: 'fold',
    version: 1,
    states: ['A', 'B'],
    triggers: ['Go', 'Stop'],
    // B + Stop is declared as an edge the engine does not have: it answers NO_TRANSITION, and stays per given.
    transitions: [
      { from: 'A', trigger: 'Go' },
      { from: 'B', trigger: 'Stop' },
    ],
    differential: { contexts: [{ ok: true }, { ok: false }] },
  };

  it('writes a pair with no edge once and keeps every case of a pair with one', () => {
    const corpus = enumerate(machine, spec);

    expect(corpus.format).toBe(2);
    expect(corpus.noTransition).toEqual({ A: ['Stop'], B: ['Go'] });
    expect(corpus.cases.filter((c) => c.trigger === 'Stop').length).toBe(2);
    expect(corpus.cases.some((c) => corpus.givens[c.given].state === 'B' && c.trigger === 'Go')).toBe(false);
  });

  it('replays a folded pair from every given in its state', () => {
    const cases = expandCorpus(enumerate(machine, spec));
    const folded = cases.filter((c) => c.given.state === 'B' && c.when.trigger === 'Go');

    expect(folded.map((c) => c.given.context)).toEqual([{ ok: false }, { ok: true }]);
    expect(folded.every((c) => c.expect.outcome === 'rejected' && c.expect.reason === 'NO_TRANSITION')).toBe(true);
  });

  it('writes one line per given, folded state and case, and reads back what it wrote', () => {
    const corpus = enumerate(machine, spec);
    const text = serializeCorpus(corpus);
    const lines = Object.keys(corpus.givens).length + Object.keys(corpus.noTransition).length + corpus.cases.length;

    expect(text.split('\n').length).toBe(lines + 13);
    expect(readCorpus(text)).toEqual(corpus);
  });

  it('refuses a corpus of any other format', () => {
    const corpus = enumerate(machine, spec);

    expect(() => readCorpus(JSON.stringify({ ...corpus, format: 3 }))).toThrow(/format 3/);
    expect(() => readCorpus(JSON.stringify({ machine: 'fold', version: 1, cases: [] }))).toThrow(/format null/);
  });

  it('refuses a case that names a given the corpus does not hold', () => {
    const corpus = enumerate(machine, spec);
    const text = JSON.stringify({ ...corpus, cases: [{ given: 'nope', trigger: 'Go', reason: 'GUARD_FAILED' }] });

    expect(() => readCorpus(text)).toThrow(/cannot replay/);
  });
});
