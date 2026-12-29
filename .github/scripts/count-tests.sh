#!/usr/bin/env bash
# Fails when the TRX files under a directory record no test. dotnet test passes when its filter
# matches nothing, so a renamed class, a filter NUnit reads differently, or a project that left the
# solution would otherwise turn a job green with nothing run. Counts the whole run, not each project:
# a folder's filter rightly leaves some projects with none (its stress project, its browser tests).
# Usage: count-tests.sh <directory with .trx files> <what ran, for the message>
set -euo pipefail
dir=$1
what=$2
ran=$(find "$dir" -name '*.trx' -exec cat {} + 2>/dev/null | { grep -o '<UnitTestResult ' || true; } | wc -l)
if [ "$ran" -eq 0 ]; then
  echo "::error::$what ran no test. Check its filter in .github/ci/packages.json."
  exit 1
fi
echo "$what ran $ran tests."
