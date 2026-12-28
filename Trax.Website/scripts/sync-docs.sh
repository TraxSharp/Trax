#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(dirname "$SCRIPT_DIR")"
CACHE_DIR="$ROOT_DIR/.docs-cache"
REPO_ROOT="$(dirname "$ROOT_DIR")"

# The docs are Trax.Docs in this same checkout, so the site is built from exactly the
# commit it was deployed from. Production deploys from the `website` branch, which the
# release workflow moves to each release tag (.github/workflows/website.yml), so the
# published docs describe released code. Pages are rendered as CommonMark with an
# allow-list for raw HTML (src/lib/mdx-options.ts).
SOURCE_DIR="$REPO_ROOT/Trax.Docs"
if [ ! -d "$SOURCE_DIR" ]; then
  echo "error: $SOURCE_DIR not found; the site is built from the Trax repository checkout" >&2
  exit 1
fi
echo "Using docs: $SOURCE_DIR"

# Clean and recreate cache
rm -rf "$CACHE_DIR"
mkdir -p "$CACHE_DIR"

# Copy all markdown files preserving directory structure.
#
# Everything under Trax.Docs is published EXCEPT the engineering-record trees below.
# find descends into dotfile directories, so .claude/ must be named explicitly or the
# agent skill and the ADR format spec get public /docs/ routes. skills/ holds the agent skills
# for apps built on Trax, which a release publishes to the skills branch, not as pages.
# AGENTS.md is the folder's entry point for contributors and their agents, not a page.
cd "$SOURCE_DIR"
find . -name "*.md" -not -name "README.md" -not -name "AGENTS.md" \
  -not -path "./adr/*" \
  -not -path "./.claude/*" \
  -not -path "./skills/*" \
  -not -path "./tools/*" \
  -not -path "./tests/*" \
  -not -path "./.github/*" \
  | while read -r file; do
  dir=$(dirname "$file")
  mkdir -p "$CACHE_DIR/$dir"
  cp "$file" "$CACHE_DIR/$file"
done

# The figures pages show (![...](/docs-images/name.svg)) are served from public/, which
# git ignores, so the site always shows the images of the commit it was built from.
IMAGES_DIR="$ROOT_DIR/public/docs-images"
rm -rf "$IMAGES_DIR"
if [ -d "$SOURCE_DIR/images" ]; then
  mkdir -p "$IMAGES_DIR"
  cp "$SOURCE_DIR"/images/* "$IMAGES_DIR"/
fi

# Every Trax package releases at one version, and a page names it in each
# <PackageReference Include="Trax.*" Version="..."> or <PackageVersion ...> it shows, and in each
# `dotnet tool install Trax.* --version ...` or `dotnet add package Trax.* --version ...`. A
# production build stamps the version of the latest release into those, so the site always tells
# a reader to install what exists; the version written in Trax.Docs is only where it was last
# edited.
# TRAX_DOCS_VERSION overrides it; outside production nothing is stamped.
#
# The same version picks the git ref the site links repository files at (Source links,
# from= captions, ADR citations): v<version> when stamped, else main.
site_ref="main"
if [ -n "${TRAX_DOCS_VERSION:-}" ] || [ "${VERCEL_ENV:-}" = "production" ]; then
  version="${TRAX_DOCS_VERSION:-}"
  if [ -z "$version" ]; then
    # The release page redirects to the latest release's tag. It is read from github.com, not
    # the REST API, because the API limits unauthenticated calls per IP and build machines
    # share theirs.
    latest=$(curl -fsS --retry 3 -o /dev/null -w '%{redirect_url}' https://github.com/TraxSharp/Trax/releases/latest)
    version="${latest##*/v}"
  fi
  if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "error: '$version' is not a release version; refusing to stamp the docs with it" >&2
    exit 1
  fi
  find "$CACHE_DIR" -name "*.md" -print0 | xargs -0 perl -pi -e \
    's/(<Package(?:Reference|Version)\s+Include="Trax\.[^"]+"\s+Version=")[^"]+"/${1}'"$version"'"/g;
     s/(dotnet\s+(?:tool\s+install|add\s+package)\s+(?:--global\s+)?Trax\.\S+\s+--version\s+)\d+\.\d+\.\d+\b/${1}'"$version"'/g'
  echo "Stamped Trax package versions with $version"
  site_ref="v$version"
fi
printf '{"ref": "%s"}\n' "$site_ref" > "$CACHE_DIR/site-ref.json"
echo "Linking repository files at $site_ref"

# ADR file names, so a citation such as `Trax.Docs/adr/0026` in a page links to the
# exact file on GitHub. ADRs themselves are not published as pages.
node "$SCRIPT_DIR/adr-index.mjs" "$REPO_ROOT" > "$CACHE_DIR/adr-index.json"

# Redirects from each page's redirect_from (read by next.config.ts), and whether each
# source: path is a file or a directory. Fails on a redirect that hides a live page or
# that two pages claim.
node "$SCRIPT_DIR/docs-index.mjs" "$CACHE_DIR" "$REPO_ROOT"

count=$(find "$CACHE_DIR" -name "*.md" | wc -l | tr -d ' ')
if [ "$count" -eq 0 ] || [ ! -f "$CACHE_DIR/index.md" ]; then
  echo "error: no docs were copied from $SOURCE_DIR (expected index.md and the page tree)" >&2
  exit 1
fi
echo "Synced docs to $CACHE_DIR"
echo "$count markdown files copied"
