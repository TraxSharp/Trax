#!/bin/sh
# Checks the Dockerfile's apk pins against the Alpine branch its base image names, as of today. Alpine keeps only a
# branch's newest build of each package, so a security rebuild removes the pinned one and the next image build
# fails. This fails first, and prints the set to pin instead.
#
#   test/apk-pins.sh            from Trax.Egress, with podman and the network
#
# It fails when apk would install anything other than exactly the pinned packages at the pinned versions.
set -eu

dockerfile=${1:-Dockerfile}
base=$(sed -n 's/^FROM \(docker\.io\/library\/alpine[^ ]*\)$/\1/p' "$dockerfile")
[ -n "$base" ] || { echo "No alpine base image in $dockerfile." >&2; exit 2; }
pinned=$(sed -n 's/^ *\([a-z0-9][a-z0-9.+_-]*\)=\([^ ]*\) *\\$/\1=\2/p' "$dockerfile" | sort)
[ -n "$pinned" ] || { echo "No pinned packages in $dockerfile." >&2; exit 2; }
# The packages the Dockerfile asks for by name; the rest of the pins are their dependencies.
wanted="nftables ca-certificates"

# What apk installs today for the two packages, unpinned, on that base: "(1/9) Installing gmp (6.3.0-r3)".
current=$(podman run --rm "$base" sh -c "apk update -q >/dev/null && apk add --simulate --no-cache $wanted" \
  | sed -n 's/^([0-9]*\/[0-9]*) Installing \([^ ]*\) (\([^)]*\))$/\1=\2/p' | sort)
[ -n "$current" ] || { echo "apk reported nothing to install for $wanted on $base." >&2; exit 2; }

if [ "$current" != "$pinned" ]; then
  echo "The egress image's apk pins are not what $base installs today. Pinned:"
  echo "$pinned" | sed 's/^/  /'
  echo "Today:"
  echo "$current" | sed 's/^/  /'
  echo "Bump the Dockerfile's pins to today's set together."
  exit 1
fi
echo "The apk pins are what $base installs today:"
echo "$pinned" | sed 's/^/  /'
