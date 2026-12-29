// ci-changes.sh against a fake git that reports a pull request's changed files: which suites run.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');

const suitesOn = (event, changed) => {
  const temp = mkdtempSync(join(tmpdir(), 'trax-ci-changes-'));
  const bin = join(temp, 'bin');
  mkdirSync(bin);
  writeFileSync(join(temp, 'changed'), changed.join('\n') + '\n');
  writeFileSync(join(bin, 'git'), `#!/bin/sh\ncat '${join(temp, 'changed')}'\n`);
  chmodSync(join(bin, 'git'), 0o755);
  const result = spawnSync('bash', ['.github/scripts/ci-changes.sh', event], {
    cwd: root,
    env: { ...process.env, PATH: `${bin}:${process.env.PATH}`, GITHUB_OUTPUT: join(temp, 'output') },
    encoding: 'utf8',
  });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  const output = readFileSync(join(temp, 'output'), 'utf8').split('\n');
  const read = (key) => JSON.parse(output.find((l) => l.startsWith(`${key}=`)).slice(key.length + 1));
  return { suites: read('suite-names'), folders: read('folders') };
};
const suitesFor = (...changed) => suitesOn('pull_request', changed).suites;

describe('deploy-cluster', () => {
  // The code its drain proof runs: the drain command and store, the drain table, the deploy
  // entry point, and the scheduler's side of a drain, its worker and its startup.
  for (const file of [
    'Trax.Effect/src/Trax.Effect.Data/Services/Drain/DrainStore.cs',
    'Trax.Effect/src/Trax.Effect.Data/Services/Drain/DrainCommand.cs',
    'Trax.Effect/src/Trax.Effect.Data/Models/Drain/PersistentDrain.cs',
    'Trax.Effect/src/Trax.Effect/Models/Drain/Drain.cs',
    'Trax.Effect/src/Trax.Effect.Data/Extensions/TraxDeployExtensions.cs',
    'Trax.Effect/src/Trax.Effect.Data.Postgres/Migrations/091_drain.sql',
    'Trax.Scheduler/src/Trax.Scheduler/Services/Drain/SchedulerDrain.cs',
    'Trax.Scheduler/src/Trax.Scheduler/Services/Operations/DrainBusyWork.cs',
    'Trax.Scheduler/src/Trax.Scheduler/Services/LocalWorkerService/LocalWorkerService.cs',
    'Trax.Scheduler/src/Trax.Scheduler/Services/SchedulerStartupService/SchedulerStartupService.cs',
  ])
    it(`runs when ${file.split('/').pop()} changes`, () => {
      assert.ok(suitesFor(file).includes('deploy-cluster'));
    });

  it('does not run for a change it does not prove', () => {
    assert.ok(!suitesFor('Trax.Effect/src/Trax.Effect/Extensions/EnumerableExtensions.cs').includes('deploy-cluster'));
  });
});

describe('a change outside every folder', () => {
  // The workflows, the actions they pin, the root's package pins and SDK: the suites with a job of their
  // own run on them as the folders do, so a change to a job's own definition is proved by that job.
  for (const file of ['.github/workflows/ci.yml', 'Directory.Packages.props', 'global.json'])
    for (const suite of ['egress', 'deploy-cluster', 'state-machine-ts', 'state-machine-rust'])
      it(`runs ${suite} when ${file} changes`, () => {
        assert.ok(suitesFor(file).includes(suite));
      });
});

describe('deploy-cluster, from the trax tool it deploys with', () => {
  for (const file of ['Trax.Cli/src/Trax.Cli/Trax.Cli.csproj', 'Trax.Cli/src/Trax.Cli/packages.lock.json'])
    it(`runs when ${file.split('/').pop()} changes`, () => {
      assert.ok(suitesFor(file).includes('deploy-cluster'));
    });

  it('does not run egress for a change in one folder that is not its own', () => {
    assert.ok(!suitesFor('Trax.Cli/src/Trax.Cli/Trax.Cli.csproj').includes('egress'));
  });
});

describe('a suite that runs only weekly', () => {
  // The stress suites: every fixture is [Explicit] and slow, so they run on CI's weekly schedule, through
  // their row's TestCategory=Stress filter, and never on a pull request or a release.
  for (const file of [
    'Trax.Api/tests/Trax.Api.Tests.Stress/Fixture.cs',
    'Trax.Scheduler/tests/Trax.Scheduler.Tests.Stress/Fixture.cs',
    '.github/workflows/ci.yml',
  ])
    for (const suite of ['api-stress', 'scheduler-stress'])
      it(`does not run ${suite} when ${file} changes`, () => {
        assert.ok(!suitesFor(file).includes(suite));
      });

  it('does not run on a release, which runs every other suite', () => {
    const { suites } = suitesOn('workflow_dispatch', []);
    assert.ok(suites.includes('book-sample'));
    assert.ok(!suites.includes('api-stress'));
  });

  it('runs alone on the weekly schedule', () => {
    assert.deepEqual(suitesOn('schedule', []), { suites: ['api-stress', 'scheduler-stress'], folders: [] });
  });

  it('selects the [Explicit] stress fixtures by their category', () => {
    const config = JSON.parse(readFileSync(join(root, '.github/ci/packages.json'), 'utf8'));
    for (const name of ['api-stress', 'scheduler-stress']) {
      const suite = config.suites.find((s) => s.name === name);
      assert.equal(suite?.ci, 'weekly');
      assert.deepEqual(filterTerms(suite.dotnet['test-args']), ['TestCategory=Stress']);
    }
  });
});

// A suite carved out of a folder's job by a filter is left out of that job by the opposite filter, so
// editing one side of the split alone drops tests from CI or runs them twice.
const filterTerms = (testArgs) => {
  const args = (testArgs ?? '').split(' ');
  const at = args.indexOf('--filter');
  return at < 0 ? [] : args[at + 1].split(/[|&]/).map((t) => t.replace(/[()]/g, ''));
};

// The folder's own job: its row under packages, or for a folder with no row (Trax.StateMachine/dotnet)
// the suite that builds its whole solution.
const folderJob = (config, folder) =>
  config.packages.find((p) => p.folder === folder && p.dotnet) ??
  config.suites.find((s) => s.folder === folder && s.dotnet?.checks);

const splitProblems = (config) => {
  const problems = [];
  for (const suite of config.suites) {
    const job = folderJob(config, suite.folder);
    // A solution of its own is in no folder's solution, so no folder job runs its tests.
    if (!job || job === suite || (suite.project?.endsWith('.slnx') && suite.project !== job.dotnet.solution)) continue;
    const excluded = new Set(filterTerms(job.dotnet['test-args']));
    for (const term of filterTerms(suite.dotnet?.['test-args'])) {
      const opposite = term.replace('~', '!~').replace(/=(?!.*=)/, '!=');
      if (term.includes('!') || excluded.has(opposite)) continue;
      problems.push(`${suite.name} runs ${term}, but the ${suite.folder} job does not leave out ${opposite}`);
    }
  }
  // Every row with a filter, a folder's or a suite's: a filter selects the [Explicit] tests it matches,
  // so each leaves those categories out unless it is the row that runs them.
  // The row that runs an [Explicit] category names it alone: NUnit selects [Explicit] tests only through
  // a filter with no negated term, so `TestCategory=Stress&TestCategory!=Timing` selects none and passes.
  for (const row of [...config.packages, ...config.suites]) {
    const terms = filterTerms(row.dotnet?.['test-args']);
    if (terms.length === 0) continue;
    const runs = ['Stress', 'Timing'].filter((category) => terms.includes(`TestCategory=${category}`));
    if (runs.length > 0) {
      for (const term of terms.filter((t) => t.includes('!')))
        problems.push(`${row.name ?? row.folder} runs [Explicit] TestCategory=${runs[0]} tests, but ${term} makes NUnit select none of them`);
      continue;
    }
    for (const category of ['Stress', 'Timing'])
      if (!terms.includes(`TestCategory!=${category}`))
        problems.push(`${row.name ?? row.folder} has a filter, which selects the [Explicit] tests it matches, but does not leave out TestCategory!=${category}`);
  }
  // And the other way: a folder job that leaves tests out names a suite that runs them, by the same
  // prefix or by a suite over the whole project of that namespace, so no exclusion drops tests from CI.
  for (const row of config.packages) {
    for (const term of filterTerms(row.dotnet?.['test-args'])) {
      if (!term.startsWith('FullyQualifiedName!~')) continue;
      const prefix = term.slice('FullyQualifiedName!~'.length);
      const runs = config.suites.some(
        (suite) =>
          suite.folder === row.folder &&
          (filterTerms(suite.dotnet?.['test-args']).includes(`FullyQualifiedName~${prefix}`) ||
            (filterTerms(suite.dotnet?.['test-args']).length === 0 && `${rootNamespace(suite)}.` === prefix)),
      );
      if (!runs) problems.push(`${row.folder} leaves out ${prefix}, but no suite runs it`);
    }
  }
  return problems;
};

// A suite's test project's root namespace: its RootNamespace, or the project's name.
const rootNamespace = (suite) => {
  if (!suite.project || suite.project.endsWith('.slnx')) return null;
  const dir = suite.project.endsWith('.csproj') ? dirname(suite.project) : suite.project;
  const name = dir.split('/').pop();
  const csproj = readFileSync(join(root, suite.folder, dir, `${name}.csproj`), 'utf8');
  return /<RootNamespace>([^<]+)<\/RootNamespace>/.exec(csproj)?.[1] ?? name;
};

describe('a suite carved out of a folder job', () => {
  const config = JSON.parse(readFileSync(join(root, '.github/ci/packages.json'), 'utf8'));

  it('is left out of the folder job, and every filtered row leaves out Stress and Timing', () => {
    assert.deepEqual(splitProblems(config), []);
  });

  it('is reported when the folder row drops one prefix the suite includes', () => {
    const broken = structuredClone(config);
    const row = broken.packages.find((p) => p.folder === 'Trax.Scheduler');
    row.dotnet['test-args'] = row.dotnet['test-args'].replace(
      '&FullyQualifiedName!~Trax.Scheduler.Tests.Integration.IntegrationTests.C',
      '',
    );
    assert.deepEqual(splitProblems(broken), [
      'scheduler-integration-a-l runs FullyQualifiedName~Trax.Scheduler.Tests.Integration.IntegrationTests.C, but the Trax.Scheduler job does not leave out FullyQualifiedName!~Trax.Scheduler.Tests.Integration.IntegrationTests.C',
    ]);
  });

  it('is reported when a filtered row stops leaving out a category of [Explicit] tests', () => {
    const broken = structuredClone(config);
    const row = broken.packages.find((p) => p.folder === 'Trax.Api');
    row.dotnet['test-args'] = row.dotnet['test-args'].replace('&TestCategory!=Timing', '');
    assert.equal(splitProblems(broken).length, 1);
    assert.match(splitProblems(broken)[0], /^Trax\.Api .*TestCategory!=Timing$/);
  });

  it('is reported when a filtered suite stops leaving out a category of [Explicit] tests', () => {
    const broken = structuredClone(config);
    const suite = broken.suites.find((s) => s.name === 'scheduler-integration-a-l');
    suite.dotnet['test-args'] = suite.dotnet['test-args'].replace('&TestCategory!=Stress', '');
    assert.deepEqual(splitProblems(broken), [
      'scheduler-integration-a-l has a filter, which selects the [Explicit] tests it matches, but does not leave out TestCategory!=Stress',
    ]);
  });

  it('is reported when the row that runs [Explicit] stress tests also negates a term', () => {
    const broken = structuredClone(config);
    const suite = broken.suites.find((s) => s.name === 'scheduler-stress');
    suite.dotnet['test-args'] += '&TestCategory!=Timing';
    assert.deepEqual(splitProblems(broken), [
      'scheduler-stress runs [Explicit] TestCategory=Stress tests, but TestCategory!=Timing makes NUnit select none of them',
    ]);
  });

  it('is reported when the folder row leaves out a prefix no suite runs', () => {
    const broken = structuredClone(config);
    const row = broken.packages.find((p) => p.folder === 'Trax.Scheduler');
    row.dotnet['test-args'] += '&FullyQualifiedName!~Trax.Scheduler.Tests.Integration.IntegrationTests.M';
    assert.deepEqual(splitProblems(broken), [
      'Trax.Scheduler leaves out Trax.Scheduler.Tests.Integration.IntegrationTests.M, but no suite runs it',
    ]);
  });
});

// Every .NET build in the repository, the book's included, imports Trax.Analyzers.InRepo.props and
// builds with -warnaserror, so a rule tightened there can break any of them.
const upstreamClosure = (config, folders) => {
  const closed = new Set(folders);
  for (let grew = true; grew; ) {
    grew = false;
    for (const p of config.packages)
      if (closed.has(p.folder))
        for (const u of p.upstream)
          if (!closed.has(u)) grew = closed.add(u);
  }
  return closed;
};

const analyzerProblems = (config) =>
  config.suites
    .filter((s) => s.dotnet && (s.ci === undefined || s.ci === true))
    .filter((s) => !upstreamClosure(config, s.upstream).has('Trax.Analyzers'))
    .map((s) => `${s.name} builds .NET under the analyzer profile, but Trax.Analyzers is not upstream of it`);

describe('a suite that builds .NET', () => {
  const config = JSON.parse(readFileSync(join(root, '.github/ci/packages.json'), 'utf8'));

  it('runs when the analyzers change', () => {
    assert.deepEqual(analyzerProblems(config), []);
  });

  it('is reported when nothing upstream of it reaches the analyzers', () => {
    const broken = structuredClone(config);
    broken.suites.find((s) => s.name === 'book-sample').upstream = [];
    assert.deepEqual(analyzerProblems(broken), [
      'book-sample builds .NET under the analyzer profile, but Trax.Analyzers is not upstream of it',
    ]);
  });

  it('runs book-sample-plain for a change to an analyzer rule', () => {
    assert.ok(suitesFor('Trax.Analyzers/rules.txt').includes('book-sample-plain'));
  });
});
