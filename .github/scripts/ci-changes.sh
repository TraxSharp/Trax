#!/usr/bin/env bash
# Decides which folders CI runs, and writes the job matrices for them to $GITHUB_OUTPUT.
#
# A folder runs when a file in it changed, or when anything upstream of it did
# (.github/ci/packages.json names each folder's upstream, and the closure is taken
# here). A change outside every folder, such as a workflow, global.json or this
# script, runs everything, and so does any event other than a pull request.
#
# A suite (packages.json "suites") is a test project, a solution or an npm folder with a job of
# its own. It runs when a folder it lists upstream is selected (so anything upstream of that
# folder too), when a changed file is under one of its paths, or, as the folders do, when a
# file outside every folder changed (its own job's definition in ci.yml among them); on any
# event but a pull request it always runs. A suite with "ci": false never runs here: it is a row
# for trax-test and for running by hand. A suite with "ci": "weekly" runs only on the weekly
# schedule (event "schedule"), and that run runs nothing else: the stress suites, whose fixtures
# are all [Explicit] and too slow for a pull request.
#
# Usage, from the repository root: ci-changes.sh <event-name>
# On a pull request the checkout must be the merge commit with its first parent
# fetched (fetch-depth: 2), so HEAD^1 is the base the pull request merges into.
set -euo pipefail

event="$1"
config=.github/ci/packages.json
all=$(jq -c '[.packages[].folder]' "$config")

# The changed paths go to jq in a file, not as an argument: a pull request that touches
# thousands of files would exceed the kernel's limit on an argument list.
changed=$(mktemp)
trap 'rm -f "$changed"' EXIT
echo '[]' > "$changed"
outside=true
if [ "$event" = pull_request ]; then
  git diff --name-only HEAD^1 HEAD | jq -R . | jq -sc . > "$changed"
  outside=$(jq -c --slurpfile changed "$changed" --argjson all "$all" -n '
    $changed[0] | map(split("/")[0]) | any(. as $t | $all | index($t) | not)')
  selected=$(jq -c --slurpfile changed "$changed" --argjson all "$all" --argjson outside "$outside" -n '
    if $outside then $all else ($changed[0] | map(split("/")[0]) | unique) end')
elif [ "$event" = schedule ]; then
  selected='[]'
else
  selected=$all
fi

# Add every folder with something already selected upstream of it, until nothing changes.
selected=$(jq -c --argjson selected "$selected" '
  .packages as $packages
  | def grow: . as $s
      | ($s + [$packages[] | select(any(.upstream[]; . as $u | $s | index($u))) | .folder]
         | unique) as $next
      | if ($next | length) == ($s | length) then $s else ($next | grow) end;
  $selected | grow' "$config")

dotnet=$(jq -c --argjson selected "$selected" \
  '[.packages[] | select(.dotnet and (.folder as $f | $selected | index($f))) | {folder} + .dotnet]' "$config")
adr=$(jq -c --argjson selected "$selected" \
  '[.packages[] | select(.adr and (.folder as $f | $selected | index($f))) | {folder} + .adr]' "$config")

if [ "$event" = schedule ]; then
  selected_suites=$(jq -c '[(.suites // [])[] | select(.ci == "weekly")]' "$config")
else
  selected_suites=$(jq -c --argjson selected "$selected" --slurpfile changed "$changed" --argjson outside "$outside" '
    ($changed[0]) as $files |
    [(.suites // [])[]
     | select(.ci == null or .ci == true)
     | select($outside
         or any(.upstream[]; . as $u | $selected | index($u))
         or any(.paths[]; . as $p | $files | any(startswith($p))))]' "$config")
fi
# A suite with a "dotnet" key runs in the suite job; one without (an npm or Cargo folder) has a job of
# its own, which reads suite-names.
suites=$(jq -c '[.[] | select(.dotnet) | {name, folder, project} + .dotnet]' <<<"$selected_suites")
suite_names=$(jq -c '[.[].name]' <<<"$selected_suites")
# The coverage each .NET job uploads: a folder's under its folder name, a suite's under its own
# name, both flagged with the top-level folder they measure.
coverage=$(jq -c --argjson dotnet "$dotnet" --argjson suites "$suites" -n '
  [($dotnet[] | select(.coverage) | {artifact: .folder, flag: .folder}),
   ($suites[] | select(.coverage) | {artifact: .name, flag: (.folder | split("/")[0])})]')

echo "Running: $(jq -r 'join(", ")' <<<"$selected")"
echo "Suites: $(jq -r 'join(", ")' <<<"$suite_names")"

{
  echo "folders=$selected"
  echo "dotnet=$dotnet"
  echo "adr=$adr"
  echo "suites=$suites"
  echo "suite-names=$suite_names"
  echo "coverage=$coverage"
} >>"${GITHUB_OUTPUT:-/dev/stdout}"
