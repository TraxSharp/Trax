// semantic-release plugin: refuses a release that would cut a new major version.
//
// The stock commit analyzer reads a `BREAKING CHANGE:` note anywhere in a commit message as a major,
// and a squash merge keeps every branch commit's message in the body, so one sub-commit's footer is
// enough. A major is permanent on nuget.org and Trax does not take one by accident (AGENTS.md
// "Releases"). verifyRelease runs after the commits are analysed and before anything is tagged, so
// a run that would cut one stops there and names the commits that asked for it.
//
// The analyzer leaves out a commit that a later `revert:` commit in the range reverts, so the way
// out is to revert the commit with the note and land its change again without it. A major that is
// meant takes this plugin out of .releaserc.json in the pull request that asks for it.
//
// .releaserc.json lists it after @semantic-release/commit-analyzer.

export function verifyRelease(_pluginConfig, context) {
  const { nextRelease, lastRelease, commits = [] } = context;
  if (nextRelease?.type !== 'major') return;
  const breaking = commits
    .filter((c) => /^[\s|*]*BREAKING[ -]CHANGE[:\s]/m.test(c.message ?? ''))
    .map((c) => `  ${c.hash.slice(0, 9)} ${c.subject ?? (c.message ?? '').split('\n')[0]}`);
  throw new Error(
    [
      `This release would cut ${nextRelease.version}, a new major after ${lastRelease?.version ?? 'nothing'}. ` +
        'Trax does not release a major from a commit note.',
      ...(breaking.length > 0 ? ['The commits that ask for it:', ...breaking] : []),
      'Revert each of them on main and land its change again without the note, then dispatch the release again.',
    ].join('\n'),
  );
}
