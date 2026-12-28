// refuse-major.mjs, and that a BREAKING CHANGE note in a squash body is what it stops: the stock
// analyzer, run here as .releaserc.json configures it, reads one as a major.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { analyzeCommits } from '@semantic-release/commit-analyzer';
import { verifyRelease } from './refuse-major.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const releaserc = JSON.parse(readFileSync(join(root, '.releaserc.json'), 'utf8'));
const pluginName = (p) => (Array.isArray(p) ? p[0] : p);
const silent = { log() {}, warn() {}, error() {}, success() {} };

const squash = {
  hash: 'a'.repeat(40),
  subject: 'fix(trains): keep the run alive (#300)',
  message: 'fix(trains): keep the run alive (#300)\n\n* fix: one\n\n* refactor: two\n\nBREAKING CHANGE: the old overload is gone',
};
const plain = { hash: 'b'.repeat(40), subject: 'feat(machines): add x (#301)', message: 'feat(machines): add x (#301)' };

const analyze = (commits) =>
  analyzeCommits({}, { commits, logger: silent, cwd: root, env: {}, options: {} });

describe('refuse-major', () => {
  it('runs right after the commit analyzer, before anything that tags or publishes', () => {
    const names = releaserc.plugins.map(pluginName);
    assert.equal(names.indexOf('./.github/release/refuse-major.mjs'), names.indexOf('@semantic-release/commit-analyzer') + 1);
  });

  it('is needed: the analyzer reads a squash body with a BREAKING CHANGE note as a major', async () => {
    assert.equal(await analyze([squash, plain]), 'major');
    assert.equal(await analyze([plain]), 'minor');
  });

  it('refuses a major, naming the commit that asks for it', () => {
    assert.throws(
      () =>
        verifyRelease({}, {
          nextRelease: { type: 'major', version: '2.0.0' },
          lastRelease: { version: '1.70.0' },
          commits: [squash, plain],
        }),
      (e) => /2\.0\.0, a new major after 1\.70\.0/.test(e.message) && e.message.includes('aaaaaaaaa fix(trains): keep the run alive (#300)') && !e.message.includes('bbbbbbbbb'),
    );
  });

  it('lets a minor and a patch through', () => {
    for (const type of ['minor', 'patch'])
      assert.doesNotThrow(() => verifyRelease({}, { nextRelease: { type, version: '1.71.0' }, commits: [plain] }));
  });
});
