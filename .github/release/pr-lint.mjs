// Checks a pull request's title, description and commits against the rules the release reads them by
// (AGENTS.md "Releases" and "Pull requests"), run by .github/workflows/pr-lint.yml.
//
// The title becomes the squash commit's subject, so its type decides the release: it is a
// conventional subject whose scope names layers, inner to outer (`fix(machines,dispatch): ...`), or
// `deps`/`deps-dev` for a dependency bump. The squash commit's body is the branch's commit messages,
// and the description's `## Release notes` section is published as written, so none of them may
// carry a `BREAKING CHANGE` note (it cuts a major, permanent on nuget.org), a work-item id, or a
// co-author or generated-by trailer. A `feat:` pull request has release notes.
//
//   PR_TITLE, PR_BODY, PR_AUTHOR in the environment; the commit messages, NUL-separated, in the file
//   named by the first argument.
import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { LAYERS, extractReleaseNotes } from './pr-release-notes.mjs';

const TYPES = ['feat', 'fix', 'perf', 'revert', 'ci', 'chore', 'docs', 'refactor', 'test', 'style', 'build'];
// Scopes that are not layers, left as written: Dependabot's.
const OTHER_SCOPES = new Set(['deps', 'deps-dev']);
const WORK_ID = /\b(?:CORE|MED|EFF|SCH|API|DSH|CLI|SAM|DOC|WS|MS)-\d+\b/g;
// A note the commit parser reads: the keyword at the start of a line (after spaces, '*' or '|'),
// then ':' or a space, as conventional-commits-parser's angular preset matches it. Prose that names
// the rule mid-line is not a note.
const BREAKING = /^[\s|*]*BREAKING[ -]CHANGE[:\s]/m;
const TRAILER = /^\s*(?:co-authored-by:|signed-off-by:.*\b(?:claude|anthropic|copilot|openai)\b)|generated with \[?(?:claude|copilot|chatgpt)/im;
const BOTS = new Set(['dependabot[bot]', 'app/dependabot']);

export function titleProblems(title) {
  const problems = [];
  const subject = /^(?<type>[a-z]+)(?:\((?<scope>[^)]*)\))?(?<bang>!?): \S/.exec(title ?? '');
  if (!subject) {
    return [`The title '${title}' is not a conventional subject (type(scope): what changed).`];
  }
  const { type, scope, bang } = subject.groups;
  if (!TYPES.includes(type)) problems.push(`'${type}' is not a commit type (${TYPES.join(', ')}).`);
  if (bang) problems.push("The title marks a breaking change with '!'. Describe it in the description instead.");
  if (scope === undefined || scope === '') {
    problems.push('The title has no scope. Name the layers it touches, inner to outer, e.g. fix(machines,dispatch).');
  } else if (!OTHER_SCOPES.has(scope)) {
    const names = scope.split(',').map((n) => n.trim());
    const order = LAYERS.map(([name]) => name);
    const unknown = names.filter((n) => !order.includes(n));
    if (unknown.length > 0) {
      problems.push(`The scope names ${unknown.map((n) => `'${n}'`).join(', ')}, not a layer (${order.join(', ')}).`);
    } else {
      const wanted = order.filter((n) => names.includes(n));
      if (names.length !== new Set(names).size || names.join(',') !== wanted.join(','))
        problems.push(`The scope lists layers inner to outer, once each: (${wanted.join(',')}), not (${scope}).`);
    }
  }
  return problems;
}

// What a text that becomes part of the squash commit or the release notes may not carry.
export function textProblems(where, text) {
  const problems = [];
  if (!text) return problems;
  if (BREAKING.test(text)) problems.push(`${where} carries a BREAKING CHANGE note, which would cut a major release.`);
  const ids = [...new Set(text.match(WORK_ID) ?? [])];
  if (ids.length > 0) problems.push(`${where} names work items (${ids.join(', ')}); the commits and the release notes are public.`);
  if (TRAILER.test(text)) problems.push(`${where} carries a co-author or generated-by trailer.`);
  return problems;
}

export function prProblems({ title, body, author, commits = [] }) {
  const problems = [...titleProblems(title), ...textProblems('The title', title)];
  // A bot's description quotes the upstream changelogs; it is not the squash commit and is never
  // published, so only its title and commits are read.
  if (!BOTS.has(author)) {
    problems.push(...textProblems('The description', body));
    if (/^feat[(:]/.test(title ?? '') && !extractReleaseNotes(body))
      problems.push('A feat: pull request has a ## Release notes section in its description, saying what a user of the packages will notice.');
  }
  for (const message of commits) {
    const subject = message.split('\n')[0];
    problems.push(...textProblems(`Commit '${subject}'`, message));
  }
  return problems;
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const commits = process.argv[2]
    ? readFileSync(process.argv[2], 'utf8').split('\0').map((m) => m.trim()).filter(Boolean)
    : [];
  const problems = prProblems({
    title: process.env.PR_TITLE,
    body: process.env.PR_BODY,
    author: process.env.PR_AUTHOR,
    commits,
  });
  for (const p of problems) console.log(`::error::${p}`);
  if (problems.length > 0) {
    console.log('Fix the title or description and the check runs again; a commit message needs the branch rewritten.');
    process.exit(1);
  }
  console.log('The title, description and commits are fine.');
}
