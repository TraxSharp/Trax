// dotnet test passes when its filter selects nothing, so a CI step that runs tests must also see that
// some ran: count-tests.sh reads the TRX files, and every dotnet test step in a workflow calls it or
// sets TreatNoTestsAsError (which works per project, so only where one project runs).
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import yaml from 'js-yaml';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const script = join(root, '.github', 'scripts', 'count-tests.sh');

const trx = (results) =>
  `<?xml version="1.0" encoding="utf-8"?><TestRun><Results>${results
    .map((name) => `<UnitTestResult testName="${name}" outcome="Passed" />`)
    .join('')}</Results></TestRun>`;

const count = (files) => {
  const dir = mkdtempSync(join(tmpdir(), 'count-tests-'));
  files.forEach((results, i) => {
    mkdirSync(join(dir, `p${i}`), { recursive: true });
    writeFileSync(join(dir, `p${i}`, `run${i}.trx`), trx(results));
  });
  return spawnSync('bash', [script, dir, 'Trax.Example'], { encoding: 'utf8' });
};

describe('count-tests.sh', () => {
  it('passes when the run recorded tests, even if one project recorded none', () => {
    const run = count([[], ['A', 'B']]);
    assert.equal(run.status, 0, run.stdout + run.stderr);
    assert.match(run.stdout, /Trax\.Example ran 2 tests\./);
  });

  it('fails when no project recorded a test', () => {
    const run = count([[], []]);
    assert.equal(run.status, 1);
    assert.match(run.stdout, /::error::Trax\.Example ran no test\./);
  });

  it('fails when there are no TRX files at all', () => {
    const run = count([]);
    assert.equal(run.status, 1);
  });
});

describe('every dotnet test step in a workflow', () => {
  const workflows = readdirSync(join(root, '.github', 'workflows')).filter((f) => /\.ya?ml$/.test(f));
  const steps = workflows.flatMap((file) => {
    const workflow = yaml.load(readFileSync(join(root, '.github', 'workflows', file), 'utf8'));
    return Object.entries(workflow.jobs ?? {}).flatMap(([job, body]) =>
      (body.steps ?? [])
        .filter((step) => typeof step.run === 'string' && /\bdotnet test\b/.test(step.run))
        .map((step) => ({ where: `${file} ${job} "${step.name}"`, run: step.run })),
    );
  });

  it('finds the steps it checks', () => {
    assert.ok(steps.length >= 3, `found ${steps.length}`);
  });

  it('fails when it ran no test', () => {
    const unchecked = steps
      .filter(({ run }) => !run.includes('count-tests.sh') && !run.includes('TreatNoTestsAsError=true'))
      .map(({ where }) => where);
    assert.deepEqual(unchecked, []);
  });

  it('writes TRX files where it counts them', () => {
    for (const { where, run } of steps.filter(({ run }) => run.includes('count-tests.sh'))) {
      assert.match(run, /--logger trx/, where);
      const counted = /count-tests\.sh"? (\S+)/.exec(run)?.[1];
      assert.ok(run.includes(`--results-directory ${counted}`), `${where} counts ${counted}`);
    }
  });
});
