import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { prProblems, textProblems, titleProblems } from './pr-lint.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const notes = '## Background\nWhy.\n\n## Release notes\nTrains can wait.\n';

describe('titleProblems', () => {
  it('accepts a type with layers inner to outer, and Dependabot\'s scope', () => {
    for (const title of [
      'fix(dispatch): refuse a stale lease',
      'feat(data,machines,security): add a view',
      'chore(deps): bump the npm-security group across 2 directories with 1 update',
      'chore(deps-dev): bump vitest',
      'test(tooling): the Ollo sample serves its context',
    ])
      assert.deepEqual(titleProblems(title), [], title);
  });

  it('refuses a title with no type, as #37 merged', () => {
    assert.match(titleProblems('Machines are the API')[0], /not a conventional subject/);
  });

  it('refuses an unknown type and a missing scope', () => {
    assert.match(titleProblems('feature(trains): x').join('\n'), /'feature' is not a commit type/);
    assert.match(titleProblems('fix: x')[0], /no scope/);
  });

  it('refuses a scope that is not a layer', () => {
    assert.deepEqual(titleProblems('fix(core): x'), [
      "The scope names 'core', not a layer (data, plumbing, trains, machines, dispatch, surface, tooling, security).",
    ]);
  });

  it('refuses layers out of order or twice, and names the order', () => {
    assert.deepEqual(titleProblems('fix(dispatch,surface,machines): x'), [
      'The scope lists layers inner to outer, once each: (machines,dispatch,surface), not (dispatch,surface,machines).',
    ]);
    assert.equal(titleProblems('fix(data,data): x').length, 1);
  });

  it("refuses '!'", () => {
    assert.match(titleProblems('feat(trains)!: x')[0], /'!'/);
  });
});

describe('textProblems', () => {
  it('refuses a BREAKING CHANGE note in any spelling the analyzer reads', () => {
    for (const text of ['BREAKING CHANGE: gone', 'x\n\nBREAKING-CHANGE: gone', 'x\n\n* BREAKING CHANGE: gone', 'x\n  BREAKING CHANGE gone'])
      assert.match(textProblems('The description', text)[0], /BREAKING CHANGE note/, text);
  });

  it('lets prose name the rule, which the parser does not read as a note', () => {
    assert.deepEqual(textProblems('The description', 'The analyzer reads a BREAKING CHANGE note as a major.'), []);
  });

  it('refuses work-item ids, each named once', () => {
    assert.deepEqual(textProblems('Commit \'x\'', 'fix API-329 and SCH-12, then API-329 again; MS-2 too'), [
      "Commit 'x' names work items (API-329, SCH-12, MS-2); the commits and the release notes are public.",
    ]);
    assert.deepEqual(textProblems('The description', 'SHA-256 and HTTP-2 and RFC-9110 are fine'), []);
  });

  it('refuses co-author and generated-by trailers', () => {
    for (const text of [
      'x\n\nCo-Authored-By: Someone <noreply@example.com>',
      'x\n\nco-authored-by: a <b@c>',
      'Body.\n\n🤖 Generated with [Claude Code](https://claude.com/claude-code)',
    ])
      assert.match(textProblems('The description', text)[0], /trailer/, text);
  });
});

describe('prProblems', () => {
  it('passes a clean pull request', () => {
    assert.deepEqual(
      prProblems({ title: 'feat(trains): wait', body: notes, author: 'someone', commits: ['feat: wait\n\nBody.'] }),
      [],
    );
  });

  it('asks a feat: pull request for release notes', () => {
    assert.deepEqual(prProblems({ title: 'feat(trains): wait', body: '## Background\nWhy.', author: 'someone' }), [
      'A feat: pull request has a ## Release notes section in its description, saying what a user of the packages will notice.',
    ]);
    assert.deepEqual(prProblems({ title: 'fix(trains): wait', body: 'Why.', author: 'someone' }), []);
  });

  it('reads every commit, which the squash keeps in its body', () => {
    const problems = prProblems({
      title: 'fix(trains): wait',
      body: '',
      author: 'someone',
      commits: ['fix: one', 'fix(API-329): two\n\nCo-Authored-By: x <y@z>'],
    });
    assert.equal(problems.length, 2);
    assert.ok(problems.every((p) => p.startsWith("Commit 'fix(API-329): two'")));
  });

  it("does not read a bot's description, which quotes upstream changelogs", () => {
    assert.deepEqual(
      prProblems({
        title: 'chore(deps): bump x',
        body: 'Release notes: BREAKING CHANGE: dropped node 18',
        author: 'dependabot[bot]',
        commits: ['chore(deps): bump x\n\nBumps x from 1 to 2.'],
      }),
      [],
    );
  });
});

describe('pr-lint.mjs, run as the workflow runs it', () => {
  const run = (env, commits) => {
    const file = join(mkdtempSync(join(tmpdir(), 'trax-pr-lint-')), 'commits');
    writeFileSync(file, commits.join('\0'));
    return spawnSync(process.execPath, [join(here, 'pr-lint.mjs'), file], {
      env: { PATH: process.env.PATH, ...env },
      encoding: 'utf8',
    });
  };

  it('fails with an error annotation per problem', () => {
    const result = run({ PR_TITLE: 'Machines are the API', PR_BODY: 'Closes WS-8', PR_AUTHOR: 'someone' }, ['fix: x']);
    assert.equal(result.status, 1);
    assert.equal(result.stdout.match(/^::error::/gm).length, 2);
  });

  it('passes a clean one', () => {
    const result = run({ PR_TITLE: 'fix(trains): x', PR_BODY: 'Why.', PR_AUTHOR: 'someone' }, ['fix: x\n\nBody.', 'test: y']);
    assert.equal(result.status, 0, result.stdout);
  });
});
