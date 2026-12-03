#!/bin/sh
# Runs the egress image in real network namespaces under rootless podman and proves what it holds, the way a
# deployment uses it:
#
#   1. a pod as Kubernetes runs it: `rules` as root with NET_ADMIN once, then `serve` as the egress uid, then the
#      check as an app uid with no capabilities;
#   2. the same pod with its sidecar stopped: nothing leaves at all (the rules fail closed);
#   3. a process of the egress uid in another container of that pod: the sidecar stops, and refuses to start beside it;
#   4. containers as compose runs them: `run` (rules, then root and every capability given up, then serve), the app
#      joining the sidecar's network and PID namespaces, and the same stop when a process of the egress uid appears;
#   5. a pod whose app opened a connection before the rules were applied, as under `podman pod restart`, where no
#      init container runs: once they are, nothing more of it leaves.
#
# The app shares one PID namespace with the sidecar, as trax deploy renders it, so the sidecar sees its processes.
# First, a control: the outside address the probes expect blocked (E2E_OUTSIDE) must answer from a container with no
# egress, or a firewall around the run would make those probes pass by itself.
# Each pod sits on a network of its own with a "database" (listed, must open) and an "other" service on the same
# port (not listed, must stay blocked), so the in-cluster allowance and the LAN refusal are both exercised.
#
# Usage, from Trax.Egress: test/e2e.sh <image> [allowed-domain]
# The allowed domain must be reachable from this machine over HTTPS (api.github.com by default). Everything it
# creates is named trax-egress-e2e-<pid> and removed on exit.
#
# The pods resolve through the network's own DNS (aardvark), as a deployment's do. On a host where aardvark does not
# answer on new networks, E2E_DNS=<resolver> gives the pods that upstream instead and lists the database by its
# address (tcp:<address>:5432), since no DNS there knows its name.
set -eu

image=${1:?usage: test/e2e.sh <image> [allowed-domain]}
domain=${2:-api.github.com}
name="trax-egress-e2e-$$"
app_uid=1654
# The public resolver the outside probes use. A firewall that allows only some of a resolver's addresses (CI's
# harden-runner allows the one it resolved for one.one.one.one) passes that one as E2E_OUTSIDE.
outside=${E2E_OUTSIDE:-1.1.1.1}
fail=0

cleanup() {
  podman pod rm -f -t 0 "$name-k8s" "$name-restart" >/dev/null 2>&1 || true
  podman rm -f -t 0 "$name-intruder" "$name-compose-egress" >/dev/null 2>&1 || true
  podman rm -f -t 0 "$name-database" "$name-other" >/dev/null 2>&1 || true
  podman network rm -f "$name" >/dev/null 2>&1 || true
}
trap cleanup EXIT INT TERM

say() { printf '\n== %s\n' "$*"; }

podman network create "$name" >/dev/null
# A listener that holds each connection open without answering, as Postgres does before the client speaks.
listener() {
  podman run -d --name "$name-$1" --network "$name" --network-alias "$1" --entrypoint sh "$image" \
    -c 'exec nc -lk -p 5432 -e cat' >/dev/null
}
listener database
listener other
other_ip=$(podman inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$name-other")
gateway=$(podman network inspect -f '{{range .Subnets}}{{.Gateway}}{{end}}' "$name")
allow="$domain tcp:database:5432"
pod_dns=""
if [ -n "${E2E_DNS:-}" ]; then
  database_ip=$(podman inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$name-database")
  pod_dns="--dns $E2E_DNS"
  allow="$domain tcp:$database_ip:5432"
fi
deny="$other_ip:5432 $gateway:80"

wait_ready() {
  i=0
  until podman exec "$1" trax-egress ready >/dev/null 2>&1; do
    i=$((i + 1))
    if [ "$i" -gt 30 ]; then
      echo "!! $1 never became ready"
      podman logs "$1" || true
      exit 1
    fi
    sleep 1
  done
}

# check <name> <how to join it>: the check as the app, in the namespaces of the pod or container named.
check() {
  label=$1
  shift
  if podman run --rm "$@" --user "$app_uid:$app_uid" --cap-drop ALL --security-opt no-new-privileges \
    -e TRAX_EGRESS_ALLOW="$allow" -e TRAX_EGRESS_CHECK_DENY="$deny" -e TRAX_EGRESS_CHECK_OUTSIDE="$outside" \
    "$image" check; then
    echo "-> $label: as intended"
  else
    echo "!! $label: the check failed; the sidecar's log:"
    podman logs --tail 40 "$label-egress" 2>&1 | grep -v '^[[:space:]]' || true
    fail=1
  fi
}

say "control: the outside destinations the probes use answer without the egress"
# The check's outside probes (DNS and TLS to $outside) must be blocked by the egress and nothing else. Behind a
# firewall that already drops that address (CI's harden-runner, unless the job allows it) they would read blocked
# whatever the egress did, so from a container with no egress both must answer first.
control() {
  # shellcheck disable=SC2086 # pod_dns is a list of options
  podman run --rm --network "$name" $pod_dns --user "$app_uid:$app_uid" --cap-drop ALL --entrypoint sh "$image" -c "$1"
}
if control "nc -z -w 5 $outside 443"; then
  echo "-> $outside:443 answers without the egress"
else
  echo "!! $outside:443 does not answer without the egress, so the probe that it is blocked would prove nothing"
  exit 1
fi
if control "nc -z -w 5 $outside 53"; then
  echo "-> DNS over TCP on $outside:53 answers without the egress"
else
  echo "!! $outside:53 does not answer over TCP without the egress, so the probe that it is blocked would prove nothing"
  exit 1
fi
# DNS over UDP to an outside resolver: CI's harden-runner answers every UDP query itself, so there the UDP probe
# cannot be told apart from the firewall and E2E_UDP_CONTROL=0 says so. Everywhere else it is checked too.
if [ "${E2E_UDP_CONTROL:-1}" = 0 ]; then
  echo "-- DNS over UDP to $outside is not checked here (E2E_UDP_CONTROL=0); its probe rests on the rules' tests"
elif control "nslookup -type=a example.com $outside >/dev/null"; then
  echo "-> DNS over UDP on $outside:53 answers without the egress"
else
  echo "!! DNS over UDP on $outside:53 does not answer without the egress, so the probe that it is blocked would prove nothing"
  exit 1
fi

say "kubernetes shape: rules, then serve, then the check as the app"
# One PID namespace for the pod, as shareProcessNamespace gives it. Without --userns=nomap: rootless podman (crun
# 1.31) cannot start a container in a pod that shares its PID namespace under nomap. A cluster's pod with
# hostUsers: false gets its user namespace from the kubelet, not from rootless podman, and is not affected.
# shellcheck disable=SC2086 # pod_dns is a list of options
podman pod create --name "$name-k8s" --network "$name" --share net,ipc,uts,pid $pod_dns >/dev/null
podman run --rm --pod "$name-k8s" --user 0:0 --cap-drop ALL --cap-add NET_ADMIN --security-opt no-new-privileges \
  -e TRAX_EGRESS_ALLOW="$allow" "$image" rules
podman run -d --pod "$name-k8s" --name "$name-k8s-egress" --cap-drop ALL --security-opt no-new-privileges \
  --read-only -e TRAX_EGRESS_ALLOW="$allow" "$image" serve >/dev/null
wait_ready "$name-k8s-egress"
check "$name-k8s" --pod "$name-k8s"
running() { [ "$(podman inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }
# The control for the uid watch below: the probes podman execs in the sidecar run as its uid, and the app's check
# ran beside it, and neither stopped it.
if running "$name-k8s-egress"; then
  echo "-> the sidecar kept serving beside its own probes and the app"
else
  echo "!! the sidecar stopped beside its own probes or the app:"
  podman logs --tail 5 "$name-k8s-egress" 2>&1 || true
  fail=1
fi

say "the check refuses to run as the egress's own uid"
if podman run --rm --pod "$name-k8s" --user 61000:61000 --cap-drop ALL -e TRAX_EGRESS_ALLOW="$allow" "$image" check \
  >/dev/null 2>&1; then
  echo "!! the check ran as the egress uid"
  fail=1
else
  echo "-> refused"
fi

say "the sidecar refuses to serve as any uid but its own"
if podman run --rm --pod "$name-k8s" --user "$app_uid:$app_uid" --cap-drop ALL "$image" serve >/dev/null 2>&1; then
  echo "!! serve ran as the app uid"
  fail=1
else
  echo "-> refused"
fi

say "fail closed: the sidecar stopped, nothing leaves"
podman stop -t 2 "$name-k8s-egress" >/dev/null
closed=$(podman run --rm --pod "$name-k8s" --user "$app_uid:$app_uid" --cap-drop ALL --entrypoint sh "$image" -c "
  out=''
  wget -q -T 5 -O /dev/null https://$domain/ 2>/dev/null && out=\"\$out https\"
  nslookup $domain >/dev/null 2>&1 && out=\"\$out dns\"
  nc -z -w 3 database 5432 2>/dev/null && out=\"\$out database\"
  nc -z -w 3 $outside 443 2>/dev/null && out=\"\$out direct\"
  echo \"\$out\"")
if [ -n "$closed" ]; then
  echo "!! with the sidecar stopped these still worked:$closed"
  fail=1
else
  echo "-> nothing left the pod"
fi

say "a process of the egress uid in another container: the sidecar stops, and refuses to start beside it"
podman start "$name-k8s-egress" >/dev/null
wait_ready "$name-k8s-egress"
podman run -d --pod "$name-k8s" --name "$name-intruder" --user 61000:61000 --cap-drop ALL --entrypoint sleep \
  "$image" 120 >/dev/null
i=0
while running "$name-k8s-egress" && [ "$i" -lt 15 ]; do
  i=$((i + 1))
  sleep 1
done
if running "$name-k8s-egress"; then
  echo "!! the sidecar kept serving beside a process of its uid"
  fail=1
elif podman logs "$name-k8s-egress" 2>&1 | grep -q 'runs as the egress uid'; then
  echo "-> stopped: $(podman logs "$name-k8s-egress" 2>&1 | grep 'runs as the egress uid' | tail -n 1)"
else
  echo "!! the sidecar stopped for another reason:"
  podman logs --tail 5 "$name-k8s-egress" 2>&1 || true
  fail=1
fi
if out=$(podman run --rm --pod "$name-k8s" --cap-drop ALL --security-opt no-new-privileges --read-only \
  -e TRAX_EGRESS_ALLOW="$allow" "$image" serve 2>&1); then
  echo "!! serve started beside a process of its uid"
  fail=1
elif echo "$out" | grep -q 'runs as the egress uid'; then
  echo "-> refused to start"
else
  echo "!! serve failed for another reason: $out"
  fail=1
fi
podman rm -f -t 0 "$name-intruder" >/dev/null

say "a connection opened before the rules: nothing more of it leaves once they are applied"
# Under `podman pod restart` the init container does not run, so the app starts beside the sidecar with no table and
# may connect anywhere before `run` applies the rules. The app holds a connection to the "other" listener (not on the
# list), which echoes what it is sent: an echo is the proof a line left the pod. A line before the rules is the
# control that the connection works; a line after them must not come back.
# Twice: in a namespace nothing tracks connections in until the rules do, as podman gives a pod, conntrack first
# sees the connection mid-stream, as new, and the rules redirect it to the proxy, which resets it. Where something
# already tracks them (docker's embedded DNS writes nat rules into every container's namespace), the connection is
# established when the rules arrive, and only the filter stands between it and the outside.
# send <line>: writes the line on the app's connection and waits up to 5 seconds for its echo.
send() {
  podman exec "$name-restart-app" sh -c "
    echo $1 >/tmp/in
    i=0
    until grep -qx $1 /tmp/out; do
      i=\$((i + 1))
      [ \$i -gt 10 ] && exit 1
      sleep 0.5
    done"
}
for tracked in no yes; do
  # shellcheck disable=SC2086 # pod_dns is a list of options
  podman pod create --name "$name-restart" --network "$name" --share net,ipc,uts $pod_dns >/dev/null
  if [ "$tracked" = yes ]; then
    podman run --rm --pod "$name-restart" --user 0:0 --cap-drop ALL --cap-add NET_ADMIN --entrypoint nft "$image" \
      'table inet e2e_tracked { chain output { type filter hook output priority 0; policy accept; ct state new counter; }; }'
  fi
  podman run -d --pod "$name-restart" --name "$name-restart-app" --user "$app_uid:$app_uid" --cap-drop ALL \
    --security-opt no-new-privileges --entrypoint sh "$image" -c "
    cd /tmp && mkfifo in && touch out
    nc $other_ip 5432 <in >out &
    exec 3>in
    exec sleep 120" >/dev/null
  if send before; then
    echo "-> tracked before the rules: $tracked; the connection to $other_ip:5432 works before them"
  else
    echo "!! tracked before the rules: $tracked; the connection to $other_ip:5432 did not work before them, so its refusal after them would prove nothing"
    fail=1
  fi
  podman run --rm --pod "$name-restart" --user 0:0 --cap-drop ALL --cap-add NET_ADMIN --security-opt no-new-privileges \
    -e TRAX_EGRESS_ALLOW="$allow" "$image" rules >/dev/null
  if send after; then
    echo "!! tracked before the rules: $tracked; a line sent after them still reached $other_ip:5432"
    fail=1
  else
    echo "-> tracked before the rules: $tracked; nothing sent after them reached $other_ip:5432"
  fi
  podman pod rm -f -t 0 "$name-restart" >/dev/null
done

say "compose shape: run applies the rules, gives up root, and serves"
# As compose runs it: containers of their own, each with a user namespace (userns_mode: nomap), the app joining the
# sidecar's network and PID namespaces (network_mode and pid).
# shellcheck disable=SC2086 # pod_dns is a list of options
podman run -d --network "$name" $pod_dns --userns=nomap --name "$name-compose-egress" --user 0:0 --cap-drop ALL \
  --cap-add NET_ADMIN --cap-add SETUID --cap-add SETGID --security-opt no-new-privileges --read-only \
  -e TRAX_EGRESS_ALLOW="$allow" "$image" run >/dev/null
wait_ready "$name-compose-egress"
status=$(podman exec "$name-compose-egress" sh -c 'grep -E "^(Uid|CapEff|CapPrm)" /proc/1/status')
echo "$status"
if echo "$status" | grep -q '^Uid:[[:space:]]*61000' && ! echo "$status" | grep -E '^Cap(Eff|Prm):' | grep -qv '0000000000000000'; then
  echo "-> the sidecar holds no root and no capability"
else
  echo "!! the sidecar kept root or a capability"
  fail=1
fi
compose_join="--userns=nomap --network container:$name-compose-egress --pid container:$name-compose-egress"
# shellcheck disable=SC2086 # compose_join is a list of options
check "$name-compose" $compose_join

say "an invalid list stops the rules step, so the pod never starts"
# shellcheck disable=SC2086 # compose_join is a list of options
if podman run --rm $compose_join --user 0:0 --cap-drop ALL --cap-add NET_ADMIN \
  -e TRAX_EGRESS_ALLOW="*.github.com" "$image" rules >/dev/null 2>&1; then
  echo "!! a wildcard was accepted"
  fail=1
else
  echo "-> refused"
fi

say "compose shape: a process of the egress uid in the app's container stops the sidecar"
# shellcheck disable=SC2086 # compose_join is a list of options
podman run -d $compose_join --name "$name-intruder" --user 61000:61000 --cap-drop ALL --entrypoint sleep \
  "$image" 120 >/dev/null
i=0
while running "$name-compose-egress" && [ "$i" -lt 15 ]; do
  i=$((i + 1))
  sleep 1
done
if running "$name-compose-egress"; then
  echo "!! the sidecar kept serving beside a process of its uid"
  fail=1
elif podman logs "$name-compose-egress" 2>&1 | grep -q 'runs as the egress uid'; then
  echo "-> stopped"
else
  echo "!! the sidecar stopped for another reason:"
  podman logs --tail 5 "$name-compose-egress" 2>&1 || true
  fail=1
fi

if [ "$fail" -ne 0 ]; then
  echo
  echo "!! the egress is not as intended"
  exit 1
fi
echo
echo "egress as intended"
