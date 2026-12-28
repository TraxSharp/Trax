// skills.yml and website.yml, the two workflows that move a branch consumers read, and
// publish-skills.sh, which commits the skills tree for approval. The shape each job depends on is
// pinned here (tokens, environments, what is pushed and how), and the shell steps run as written
// against a fake gh.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import yaml from 'js-yaml';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const load = (name) => yaml.load(readFileSync(join(root, '.github', 'workflows', name), 'utf8'));
const skills = load('skills.yml');
const website = load('website.yml');

const step = (job, name) => {
  const found = job.steps.find((s) => s.name === name);
  assert.ok(found, `no step named '${name}'`);
  return found;
};
const runStep = (script, cwd, env) =>
  spawnSync('bash', ['-e', '-c', script], { cwd, env: { ...process.env, ...env }, encoding: 'utf8' });

// A directory with a fake gh in bin/, which runs `script` (sh) with the arguments it was given.
const fakeGh = (script) => {
  const dir = mkdtempSync(join(tmpdir(), 'trax-skills-'));
  mkdirSync(join(dir, 'bin'));
  writeFileSync(join(dir, 'bin', 'gh'), `#!/bin/sh\necho "gh $*" >> '${join(dir, 'calls')}'\n${script}\n`);
  chmodSync(join(dir, 'bin', 'gh'), 0o755);
  return dir;
};
const callsOf = (dir) => (existsSync(join(dir, 'calls')) ? readFileSync(join(dir, 'calls'), 'utf8') : '');

describe('skills.yml', () => {
  it('holds no permission by default, and each job only what it needs', () => {
    assert.deepEqual(skills.permissions, {});
    assert.deepEqual(skills.jobs.stage.permissions, { contents: 'read' });
    assert.deepEqual(skills.jobs.prepare.permissions, { contents: 'write' });
    assert.deepEqual(skills.jobs.publish.permissions, {});
  });

  it('blocks egress in every job', () => {
    for (const [name, job] of Object.entries(skills.jobs)) {
      assert.equal(job.steps[0].name, 'Harden runner', name);
      assert.equal(job.steps[0].with['egress-policy'], 'block', name);
    }
  });

  it('runs only when dispatched, one run at a time', () => {
    assert.deepEqual(Object.keys(skills.on), ['workflow_dispatch']);
    assert.equal(skills.concurrency['cancel-in-progress'], false);
  });

  describe('stage', () => {
    const stage = skills.jobs.stage;

    it('checks the skills branch rules before anything else', () => {
      assert.equal(stage.steps[1].name, 'The skills branch refuses updates');
    });

    const rules = (types) => {
      const dir = fakeGh(`echo '${types}'`);
      const result = runStep(step(stage, 'The skills branch refuses updates').run, dir, {
        PATH: `${join(dir, 'bin')}:${process.env.PATH}`,
        GITHUB_REPOSITORY: 'TraxSharp/Trax',
      });
      return { result, calls: callsOf(dir) };
    };

    it('reads the rules in force on skills', () => {
      const { result, calls } = rules('deletion non_fast_forward update');
      assert.equal(result.status, 0, result.stdout + result.stderr);
      assert.match(calls, /^gh api repos\/TraxSharp\/Trax\/rules\/branches\/skills /m);
    });

    for (const missing of ['update', 'deletion', 'non_fast_forward'])
      it(`stops when the branch has no ${missing} rule`, () => {
        const present = ['deletion', 'non_fast_forward', 'update'].filter((r) => r !== missing).join(' ');
        const { result } = rules(present);
        assert.equal(result.status, 1);
        assert.match(result.stdout, new RegExp(`no '${missing}' rule`));
      });

    it('accepts only a release tag, dispatched from main', () => {
      const check = step(stage, 'Only a release tag').run;
      const run = (ref, githubRef = 'refs/heads/main') => {
        const dir = mkdtempSync(join(tmpdir(), 'trax-skills-ref-'));
        return runStep(check, dir, { REF: ref, GITHUB_REF: githubRef, GITHUB_OUTPUT: join(dir, 'out') });
      };
      assert.equal(run('v1.70.0').status, 0);
      assert.equal(run('main').status, 1);
      assert.equal(run('v1.70.0-rc.1').status, 1);
      assert.equal(run('v1.70.0', 'refs/heads/feature').status, 1);
    });

    it('stages the tag, and only a tag main holds', () => {
      const checkout = step(stage, 'Checkout the tag');
      assert.equal(checkout.with.ref, 'refs/tags/${{ inputs.ref }}');
      assert.equal(checkout.with['persist-credentials'], false);
      assert.match(step(stage, 'Only a tag on main').run, /merge-base --is-ancestor HEAD refs\/remotes\/origin\/main/);
    });
  });

  describe('prepare', () => {
    const prepare = skills.jobs.prepare;

    it('checks out only the scripts, without the token, and checks the artifact against stage', () => {
      const checkout = step(prepare, 'Checkout the scripts');
      assert.equal(checkout.with['persist-credentials'], false);
      assert.equal(checkout.with['sparse-checkout'], '.github/scripts');
      assert.match(step(prepare, 'Verify the skills are the ones stage staged').run, /sha256sum --check --strict/);
    });

    it('commits to skills-next on top of skills, never to skills', () => {
      assert.match(step(prepare, 'Commit to skills-next').run, /publish-skills\.sh skills "\$GITHUB_REPOSITORY" skills skills-next /);
    });
  });

  describe('publish', () => {
    const publish = skills.jobs.publish;
    const move = step(publish, 'Move the skills branch and tag it').run;

    it('waits on the skills-deploy environment, after prepare', () => {
      assert.equal(publish.environment, 'skills-deploy');
      assert.deepEqual(publish.needs, ['stage', 'prepare']);
    });

    it('fast-forwards: the push is never forced', () => {
      assert.match(move, /git push "\$remote" "\$SHA:refs\/heads\/skills" "\$SHA:refs\/tags\/\$tag"/);
      assert.doesNotMatch(move, /--force|\+\$SHA|\+refs/);
    });

    it('never moves a tag, and pins github.com\'s host key', () => {
      assert.match(move, /already names \$existing/);
      assert.match(move, /StrictHostKeyChecking=yes/);
      assert.match(publish.steps.find((s) => s.env?.GITHUB_HOST_KEY).env.GITHUB_HOST_KEY, /^github\.com ssh-ed25519 /);
    });

    it('refuses what prepare handed on unless it is a commit id', () => {
      const dir = mkdtempSync(join(tmpdir(), 'trax-skills-publish-'));
      const result = runStep(move, dir, { SHA: 'main', VERSION: '1.70.0', DEPLOY_KEY: 'k', RUNNER_TEMP: dir });
      assert.equal(result.status, 1);
      assert.match(result.stdout, /not a commit/);
    });
  });
});

describe('website.yml', () => {
  const publish = website.jobs.publish;
  const move = step(publish, 'Move the website branch').run;

  it('holds no token, and waits on the website-deploy environment', () => {
    assert.deepEqual(website.permissions, {});
    assert.deepEqual(publish.permissions, {});
    assert.equal(publish.environment, 'website-deploy');
    assert.equal(publish.steps[0].with['egress-policy'], 'block');
  });

  const run = (ref, githubRef = 'refs/heads/main') => {
    const dir = mkdtempSync(join(tmpdir(), 'trax-website-'));
    return runStep(move, dir, { REF: ref, GITHUB_REF: githubRef, DEPLOY_KEY: '', RUNNER_TEMP: dir });
  };

  it('refuses anything but a release tag or main, dispatched from main', () => {
    assert.match(run('feature').stdout, /neither a release tag/);
    assert.match(run('v1.70').stdout, /neither a release tag/);
    assert.match(run('main', 'refs/heads/feature').stdout, /Dispatch this workflow from main/);
    // A valid ref goes on to the key, which this run does not have.
    assert.match(run('v1.70.0').stdout, /WEBSITE_DEPLOY_KEY is not set/);
    assert.match(run('main').stdout, /WEBSITE_DEPLOY_KEY is not set/);
  });

  it('names the ref in full, and publishes only a commit main holds', () => {
    assert.match(move, /ref=refs\/heads\/main; else ref="refs\/tags\/\$REF"/);
    assert.match(move, /merge-base --is-ancestor "\$sha" refs\/remotes\/origin\/main/);
  });
});

describe('publish-skills.sh', () => {
  const head = 'a'.repeat(40);
  const blob = (text) => createHash('sha1').update(`blob ${Buffer.byteLength(text)}\0${text}`).digest('hex');

  // Runs the script over `staged` (path -> contents) against a fake gh whose live branch holds
  // `existing` (path -> contents); `staging` says whether skills-next exists yet.
  const publish = ({ staged, existing, live = true, staging = true }) => {
    const tree = Object.entries(existing)
      .map(([p, text]) => `${p}\t${blob(text)}`)
      .join('\n');
    const dir = fakeGh(`
case "$*" in
  "api repos/o/r/git/ref/heads/skills --jq .object.sha") ${live ? `echo ${head}` : 'exit 1'} ;;
  "api repos/o/r/git/commits/${head} --jq .tree.sha") echo tree1 ;;
  "api repos/o/r/git/trees/tree1?recursive=1 --jq"*) cat "$(dirname "$0")/../tree" ;;
  "api repos/o/r/git/ref/heads/skills-next --silent") ${staging ? 'exit 0' : 'exit 1'} ;;
  "api graphql --input "*) cp "$4" "$(dirname "$0")/../body.json"; echo ${'c'.repeat(40)} ;;
esac`);
    writeFileSync(join(dir, 'tree'), tree ? `${tree}\n` : '');
    const out = join(dir, 'staged');
    mkdirSync(out);
    for (const [p, text] of Object.entries(staged)) {
      mkdirSync(dirname(join(out, p)), { recursive: true });
      writeFileSync(join(out, p), text);
    }
    const result = spawnSync('bash', [join(root, '.github/scripts/publish-skills.sh'), out, 'o/r', 'skills', 'skills-next', 'Trax 1.70.0'], {
      cwd: dir,
      env: { ...process.env, PATH: `${join(dir, 'bin')}:${process.env.PATH}`, GITHUB_OUTPUT: join(dir, 'output'), GITHUB_STEP_SUMMARY: join(dir, 'summary') },
      encoding: 'utf8',
    });
    const body = existsSync(join(dir, 'body.json')) ? JSON.parse(readFileSync(join(dir, 'body.json'), 'utf8')) : null;
    const output = existsSync(join(dir, 'output')) ? readFileSync(join(dir, 'output'), 'utf8') : '';
    return { result, body, output, calls: callsOf(dir) };
  };

  it('commits nothing when the live branch already holds the tree, and hands on its head', () => {
    const files = { 'SKILL.md': 'one\n', '.claude-plugin/plugin.json': '{}\n' };
    const { result, body, output, calls } = publish({ staged: files, existing: files });
    assert.equal(result.status, 0, result.stdout + result.stderr);
    assert.equal(body, null);
    assert.doesNotMatch(calls, /graphql|PATCH|git\/refs /);
    assert.equal(output, `commit=${head}\n`);
  });

  it('commits the staged tree on the live head, deleting what is no longer staged', () => {
    const { result, body, output, calls } = publish({
      staged: { 'SKILL.md': 'two\n', 'new/SKILL.md': 'new\n' },
      existing: { 'SKILL.md': 'one\n', 'old/SKILL.md': 'old\n' },
    });
    assert.equal(result.status, 0, result.stdout + result.stderr);
    const input = body.variables.input;
    assert.deepEqual(input.branch, { repositoryNameWithOwner: 'o/r', branchName: 'skills-next' });
    assert.equal(input.expectedHeadOid, head);
    assert.deepEqual(input.message, { headline: 'Trax 1.70.0' });
    assert.deepEqual(
      input.fileChanges.additions.map((a) => [a.path, Buffer.from(a.contents, 'base64').toString()]).sort(),
      [['SKILL.md', 'two\n'], ['new/SKILL.md', 'new\n']],
    );
    assert.deepEqual(input.fileChanges.deletions, [{ path: 'old/SKILL.md' }]);
    // skills-next starts again at the live head, so the commit's parent is what skills names.
    assert.match(calls, new RegExp(`api -X PATCH repos/o/r/git/refs/heads/skills-next -f sha=${head} -F force=true`));
    assert.doesNotMatch(calls, /refs\/heads\/skills /);
    assert.equal(output, `commit=${'c'.repeat(40)}\n`);
  });

  it('creates skills-next the first time', () => {
    const { result, calls } = publish({ staged: { 'SKILL.md': 'two\n' }, existing: { 'SKILL.md': 'one\n' }, staging: false });
    assert.equal(result.status, 0, result.stdout + result.stderr);
    assert.match(calls, new RegExp(`api repos/o/r/git/refs -f ref=refs/heads/skills-next -f sha=${head}`));
  });

  it('stops when there is no live branch', () => {
    const { result, calls } = publish({ staged: { 'SKILL.md': 'x\n' }, existing: {}, live: false });
    assert.equal(result.status, 1);
    assert.match(result.stdout, /has no skills branch/);
    assert.doesNotMatch(calls, /graphql/);
  });
});
