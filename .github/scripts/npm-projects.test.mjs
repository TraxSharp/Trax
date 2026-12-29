// Every npm project in the repository (a folder with a committed package-lock.json) gets Dependabot's
// security updates, and a CI job installs it from its lockfile, so a bump that breaks it shows on the
// pull request that makes it.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import yaml from 'js-yaml';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const SKIPPED = new Set(['.git', 'node_modules', 'bin', 'obj', 'target', 'dist', '.next']);

// npm projects no CI job builds, each with why.
const NOT_BUILT = new Map([
  ['Trax.Samples/scripts/recordings', 'run by hand to record the samples for traxsharp.net; it drives a running sample'],
  ['Trax.Samples/scripts/screenshots', 'run by hand to photograph the samples for traxsharp.net; it drives a running sample'],
]);

const npmProjects = () => {
  const found = [];
  const walk = (dir) => {
    for (const entry of readdirSync(dir, { withFileTypes: true })) {
      if (entry.isDirectory() && !SKIPPED.has(entry.name)) walk(join(dir, entry.name));
      else if (entry.name === 'package-lock.json') found.push(relative(root, dir).replace(/\\/g, '/') || '.');
    }
  };
  walk(root);
  return found.sort();
};

const dependabotNpm = (config) =>
  new Set(
    config.updates
      .filter((u) => u.ecosystem === 'npm' || u['package-ecosystem'] === 'npm')
      .flatMap((u) => u.directories ?? [u.directory])
      .map((d) => d.replace(/^\//, '').replace(/\/$/, '') || '.'),
  );

// The npm folders a CI job installs: named in ci.yml (a job's working directory or env), or in a
// packages.json row's web or npm keys, relative to its folder. The root is the release-tooling job's.
const builtInCi = (ciText, packages) => {
  const rows = [...packages.packages, ...packages.suites].filter((r) => r.ci === undefined || r.ci === true);
  const fromRows = rows.flatMap((r) => [r.dotnet?.web, ...(r.dotnet?.npm ?? [])].filter(Boolean).map((d) => `${r.folder}/${d}`));
  return (dir) => dir === '.' || fromRows.includes(dir) || new RegExp(`(^|[\\s:'"])${dir.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(/|['"\\s]|$)`, 'm').test(ciText);
};

const problems = ({ projects, dependabot, ciText, packages }) => {
  const covered = dependabotNpm(dependabot);
  const built = builtInCi(ciText, packages);
  const found = [];
  for (const dir of projects) {
    if (!covered.has(dir)) found.push(`${dir} has a package-lock.json but no npm entry in .github/dependabot.yml`);
    if (!NOT_BUILT.has(dir) && !built(dir)) found.push(`${dir} has a package-lock.json but no CI job installs and builds it`);
  }
  for (const dir of NOT_BUILT.keys())
    if (!projects.includes(dir)) found.push(`${dir} is in NOT_BUILT but is not an npm project; remove it`);
  return found;
};

describe('every npm project', () => {
  const actual = {
    projects: npmProjects(),
    dependabot: yaml.load(readFileSync(join(root, '.github/dependabot.yml'), 'utf8')),
    ciText: readFileSync(join(root, '.github/workflows/ci.yml'), 'utf8'),
    packages: JSON.parse(readFileSync(join(root, '.github/ci/packages.json'), 'utf8')),
  };

  it('finds the projects', () => {
    assert.ok(actual.projects.includes('Trax.StateMachine/ts'));
    assert.ok(actual.projects.includes('Trax.Samples/book/ShopfrontPlain/web'));
  });

  it('has a Dependabot entry and a CI job', () => {
    assert.deepEqual(problems(actual), []);
  });

  it('is reported when a new one has neither', () => {
    const broken = { ...actual, projects: [...actual.projects, 'Trax.Samples/samples/New/web'] };
    assert.deepEqual(problems(broken), [
      'Trax.Samples/samples/New/web has a package-lock.json but no npm entry in .github/dependabot.yml',
      'Trax.Samples/samples/New/web has a package-lock.json but no CI job installs and builds it',
    ]);
  });

  it('does not count a folder whose name only starts the same as a built one', () => {
    const broken = { ...actual, projects: [...actual.projects, 'Trax.StateMachine/ts-old'] };
    assert.ok(problems(broken).includes('Trax.StateMachine/ts-old has a package-lock.json but no CI job installs and builds it'));
  });
});
