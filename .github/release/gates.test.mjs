// The checks a pull request's merge can require: CI result, Supply chain result, CodeQL result and
// PR lint. Each runs on every pull request (a required check on a workflow filtered by paths waits
// for ever), and each result job waits on every other job of its workflow and fails when one failed.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import yaml from 'js-yaml';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const load = (name) => yaml.load(readFileSync(join(root, '.github', 'workflows', name), 'utf8'));

const runStep = (script, env) =>
  spawnSync('bash', ['-e', '-c', script], { env: { ...process.env, ...env }, encoding: 'utf8' });

for (const [file, check] of [
  ['ci.yml', 'CI result'],
  ['supply-chain.yml', 'Supply chain result'],
  ['codeql.yml', 'CodeQL result'],
]) {
  describe(`${file}'s ${check}`, () => {
    const workflow = load(file);
    const result = workflow.jobs.result;

    it('runs on every pull request to main', () => {
      assert.deepEqual(workflow.on.pull_request, { branches: ['main'] });
    });

    it('always runs, and waits on every other job', () => {
      assert.equal(result.name, check);
      assert.equal(result.if, 'always()');
      const others = Object.keys(workflow.jobs).filter((j) => j !== 'result' && j !== 'coverage');
      assert.deepEqual([...result.needs].sort(), others.sort());
    });

    const check_ = (results) => runStep(result.steps.at(-1).run, { RESULTS: results });
    it('fails when a job failed or was cancelled, and passes one that was skipped', () => {
      assert.equal(check_('success skipped success').status, 0);
      assert.equal(check_('success failure').status, 1);
      assert.equal(check_('cancelled success').status, 1);
    });
  });
}

describe('supply-chain.yml', () => {
  const workflow = load('supply-chain.yml');
  const pick = workflow.jobs.changes.steps.find((s) => s.name === 'Pick the checks').run;

  const picks = (...changed) => {
    const dir = mkdtempSync(join(tmpdir(), 'trax-supply-chain-'));
    mkdirSync(join(dir, 'bin'));
    writeFileSync(join(dir, 'changed'), changed.join('\n') + '\n');
    writeFileSync(join(dir, 'bin', 'git'), `#!/bin/sh\ncat '${join(dir, 'changed')}'\n`);
    chmodSync(join(dir, 'bin', 'git'), 0o755);
    const run = runStep(pick, { PATH: `${join(dir, 'bin')}:${process.env.PATH}`, GITHUB_OUTPUT: join(dir, 'out') });
    assert.equal(run.status, 0, run.stdout + run.stderr);
    return Object.fromEntries(
      readFileSync(join(dir, 'out'), 'utf8').trim().split('\n').map((l) => l.split('=')),
    );
  };

  it('reviews the dependencies for every manifest, lockfile and image', () => {
    for (const file of [
      'Directory.Packages.props',
      'global.json',
      'Trax.Core/src/Trax.Core/Trax.Core.csproj',
      'Trax.Core/src/Trax.Core/packages.lock.json',
      'Trax.Core/.config/dotnet-tools.json',
      'Trax.Website/package.json',
      'Trax.Website/package-lock.json',
      'Trax.StateMachine/rust/Cargo.lock',
      'Trax.StateMachine/rust/core/Cargo.toml',
      'Trax.Egress/Dockerfile',
      'Trax.Scheduler/tests/Trax.Scheduler.Sandbox.Image/Containerfile',
      'Trax.Samples/docker-compose.yml',
    ])
      assert.deepEqual(picks(file), { dependencies: 'true', workflows: 'false' }, file);
  });

  it('audits the workflows for a change under .github', () => {
    assert.deepEqual(picks('.github/workflows/ci.yml'), { dependencies: 'true', workflows: 'true' });
  });

  it('skips both for a change to code only', () => {
    assert.deepEqual(picks('Trax.Core/src/Trax.Core/Train.cs', 'Trax.Docs/index.md'), { dependencies: 'false', workflows: 'false' });
  });

  it('runs each check only when it has something to read', () => {
    assert.equal(workflow.jobs['dependency-review'].if, "needs.changes.outputs.dependencies == 'true'");
    assert.equal(workflow.jobs.zizmor.if, "needs.changes.outputs.workflows == 'true'");
    assert.equal(workflow.jobs['dependency-review'].steps.at(-1).with['fail-on-severity'], 'low');
  });
});

describe('pr-lint.yml', () => {
  const workflow = load('pr-lint.yml');
  const lint = workflow.jobs.lint;

  it('runs again when the title or description is edited', () => {
    assert.deepEqual(workflow.on.pull_request.types, ['opened', 'edited', 'synchronize', 'reopened']);
    assert.equal(lint.name, 'PR lint');
  });

  it('reads only, and blocks egress', () => {
    assert.deepEqual(workflow.permissions, {});
    assert.deepEqual(lint.permissions, { contents: 'read', 'pull-requests': 'read' });
    assert.equal(lint.steps[0].with['egress-policy'], 'block');
  });

  it('hands the title and description over in the environment, never into the script', () => {
    for (const s of lint.steps.filter((s) => s.run)) assert.doesNotMatch(s.run, /\$\{\{/);
    const check = lint.steps.find((s) => s.name === 'Check the title, description and commits');
    assert.equal(check.env.PR_TITLE, '${{ github.event.pull_request.title }}');
    assert.equal(check.env.PR_BODY, '${{ github.event.pull_request.body }}');
    assert.match(check.run, /^node \.github\/release\/pr-lint\.mjs /);
  });
});
