# SupportDesk

A help desk whose tickets route themselves. A customer writes in, and the ticket goes where what they wrote says it
should: a refund to the refunds team, an outage or a break-in to an escalation, a how-to question to an article from
the help centre. A customer who writes again is read for whether they are upset, and an escalated problem for how bad
it is. Everything is written as features: the lexicon declares each decision and every answer it may give, the
scenarios say where each answer goes, and a decider supplies the answer. The decider never chooses a path; the
machine's rules do.

| You write | Trax derives |
| --- | --- |
| [`features/triage.feature`](features/triage.feature), [`features/follow-ups.feature`](features/follow-ups.feature), [`features/escalations.feature`](features/escalations.feature) | [`machines/ticket.ir.json`](machines/ticket.ir.json) |
| [`features/supportdesk.lexicon`](features/supportdesk.lexicon): the customer, the ticket, three decisions and the tickets view | [`machines/host.json`](machines/host.json): who may do what, the view, and each deciding state's decision |
| | [`machines/access.txt`](machines/access.txt) and [`machines/glossary.json`](machines/glossary.json) |
| `trax machine eval` records | [`features/*.answers`](features/triage.answers): the decider's answer to every example, committed and checked |

## What it shows

- 🟤 One actor, a **customer**, who owns their tickets and reads them through the **tickets** view (🟢), which shows
  each ticket's route and the refund asked for.
- 🟣 **ticket-route**, a choice: `Refund`, `Escalate` or `SelfServe`, with a bar on each answer and on the decision.
  `Refund` is `costly`: the refunds team pays back at most 200 on its own, so the outcome that takes it is guarded on
  the refund the customer asked for, and a larger one goes to a person however sure the decider is. An answer under
  its bar is unsure and goes to a person; so does a triage that fails or is called off.
- 🟣 **upset**, a yes or no on a follow-up: an upset customer goes to a team lead. It refuses to guess, so an answer
  under its bar fails, and the ticket stays with a person.
- 🟣 **severity**, a score on the impact an escalated customer reports: `Critical` is an incident, `Minor` or `Major`
  goes to engineering, and so does an assessment nobody can make.
- 🔵 Each decision is asked when the customer's own move enters its state (`sends`, `follows up`, `reports`), never by
  an answer chaining into the next decision with nobody present.
- 💟 Each decision runs as Trax's library train, which hands the decider the one field the decision is `About:` and
  nothing else of the ticket, and records the answer on the run for the operations console.
- The decisions are held to a budget per customer (`DecisionBudget` in `Program.cs`), since each one is a paid call
  once a model answers it.

The decider is [`KeywordTriage`](Trax.Samples.SupportDesk.Api/Deciders/KeywordTriage.cs), a keyword table standing in
for a model, so the sample runs with no model and no network. It is registered under the key the lexicon's
`Decided by: support-model` names. A host with a model registers its decider under that key instead
(`AddSystemOneDecider`, or any `IDecider`), and nothing else changes.

## Run it

From the `Trax.Samples` folder, with Docker running, `curl` and `jq`:

```bash
samples/SupportDesk/demo.sh
```

It starts the database and the host on http://localhost:5225, signs in as Ada, sends four tickets (a small refund, a
large one, an outage and a how-to question), and prints where each went:

```
Ada's tickets:
  With the refunds team (refund asked: 40)
  With a person (refund asked: 450)
  Escalated (refund asked: 0)
  Answered from the help centre (refund asked: 0)
```

The host runs only the documents it generates; the script sends each by the id in
[`client/manifest.json`](client/manifest.json), which the host exports. The operations console is at
http://localhost:5225/trax/dashboard: sign in with a token for the `operator` role, and each decision's run shows the
answer it was given. Sign-in is a token per person from `POST /dev/token`, Development only, signed with a demo key
the host refuses to start with anywhere else.

## Change a feature

From the repository root, after editing `features/`:

```bash
dotnet run --project Trax.Cli/src/Trax.Cli -- machine from-gherkin \
  --features Trax.Samples/samples/SupportDesk/features --out Trax.Samples/samples/SupportDesk/machines
dotnet run --project Trax.Cli/src/Trax.Cli -- machine run \
  --features Trax.Samples/samples/SupportDesk/features --machines Trax.Samples/samples/SupportDesk/machines
(cd Trax.Samples/samples/SupportDesk/Trax.Samples.SupportDesk.Api && ASPNETCORE_ENVIRONMENT=Production \
  dotnet run --no-launch-profile -- --trax-export-client ../client/manifest.json)
```

Then ask the decider every example again and record its answers:

```bash
dotnet build Trax.Samples/samples/SupportDesk/Trax.Samples.SupportDesk.Api
dotnet run --project Trax.Cli/src/Trax.Cli -- machine eval \
  --features Trax.Samples/samples/SupportDesk/features \
  --decider Trax.Samples/samples/SupportDesk/Trax.Samples.SupportDesk.Api/bin/Debug/net10.0/Trax.Samples.SupportDesk.Api.dll \
  --model keyword-triage-1
```

`eval` plays every scenario that names a decision's outcome, asks the decider the case with the text the host would
hand it, reports how often its answer routes where the scenario says, and writes `<name>.answers` beside each
feature: the answer, the decision's fingerprint and a hash of the text, never the text. Today the keyword decider
routes 8 of the 9 triage examples as the features say: it has no keyword for "My card was charged but the order page
says the payment failed", answers with a guess, and the bar sends the ticket to a person. That is over the
decision's `Eval: at least 0.8`. A reworded question, an edited message or a new scenario makes the recorded answers
stale, and so does an accuracy under the floor; `trax machine eval --check` and `trax machine from-gherkin --check`
both fail until `eval` runs again. With a model, `--endpoint` names it in place of `--decider`.

## Tests

[`Trax.Samples.SupportDesk.E2E`](../../tests/Trax.Samples.SupportDesk.E2E) runs the features three ways, with no
model:

- **In memory**, on the committed machines, as `trax machine run` runs them:
  [`InMemoryRunTests`](../../tests/Trax.Samples.SupportDesk.E2E/InMemoryRunTests.cs). Each decision is answered from
  the When that names its outcome. It also checks the committed machines are what the features derive, and that a
  refund over the limit goes to a person even when the When says refunds.
- **Against the host**, through the Reqnroll bindings of `Trax.StateMachine.Gherkin.Reqnroll`, every person a user of
  their own: [`Hooks`](../../tests/Trax.Samples.SupportDesk.E2E/Hooks.cs) and the feature files themselves. The host
  is the one this folder ships, with the bindings' decider registered under `support-model` in place of the keyword
  table, so its own rules route each answer. The three scenarios about a decision called off are tagged
  `@in-memory`: only the host cancels a decision's run, so no step can make it happen there.
- **The recorded answers**, checked by the `trax` tool this commit builds:
  [`AnswersTests`](../../tests/Trax.Samples.SupportDesk.E2E/AnswersTests.cs).
