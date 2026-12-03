#!/usr/bin/env bash
# Runs the SupportDesk sample and sends four of Ada's tickets through it, then prints where each one went, as the
# tickets view shows it. The host keeps running until you press Ctrl+C, with the operations console at
# http://localhost:5225/trax/dashboard. Needs curl and jq. From the Trax.Samples folder:   samples/SupportDesk/demo.sh
set -euo pipefail
cd "$(dirname "$0")/../.."

host=http://localhost:5225
manifest=samples/SupportDesk/client/manifest.json

docker compose up -d database
dotnet run --project samples/SupportDesk/Trax.Samples.SupportDesk.Api &
pid=$!
trap 'kill $pid 2>/dev/null || true' EXIT
until curl -fsS "$host/trax/health" >/dev/null 2>&1; do sleep 1; done

token=$(curl -fsS -X POST "$host/dev/token" -H 'Content-Type: application/json' \
  -d '{"name":"Ada","role":"customer"}' | jq -r .token)

# The host runs only the documents it generated, each sent by the id the exported manifest lists for it.
op() { jq -r --arg op "$1" '.machines[] | select(.id == "ticket") | .documents[] | select(.operation == $op) | .id' "$manifest"; }
view=$(jq -r '.views[] | select(.operation == "tickets") | .id' "$manifest")
request() { od -An -N8 -tx8 /dev/urandom | tr -d ' \n'; }
send() {
  curl -fsS "$host/trax/graphql" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' -d "$1"
}

# A ticket: started, the refund asked for (0 for none), then sent with its message.
ticket() {
  local id
  id=$(send "$(jq -nc --arg op "$(op start)" --arg r "$(request)" '{id: $op, variables: {requestId: $r}}')" \
    | jq -r '.data.machines.ticket.start.id')
  if [ "$2" != 0 ]; then
    send "$(jq -nc --arg op "$(op claim)" --arg id "$id" --arg r "$(request)" --argjson refund "$2" \
      '{id: $op, variables: {id: $id, input: {refund: $refund}, requestId: $r}}')" >/dev/null
  fi
  send "$(jq -nc --arg op "$(op send)" --arg id "$id" --arg r "$(request)" --arg message "$1" \
    '{id: $op, variables: {id: $id, input: {message: $message}, requestId: $r}}')" >/dev/null
  echo "sent: $1"
}

ticket "I was charged twice for order 1182, I want my money back" 40
ticket "My new laptop arrived with a cracked screen. I want a full refund, not a repair." 450
ticket "The dashboard has been down since 9am and none of my team can log in" 0
ticket "How do I change the email address on my account?" 0

sleep 3
echo
echo "Ada's tickets:"
send "$(jq -nc --arg op "$view" '{id: $op, variables: {}}')" \
  | jq -r '.data.views.tickets[] | "  \(.ticket.route) (refund asked: \(.ticket.refund))"'

wait $pid
