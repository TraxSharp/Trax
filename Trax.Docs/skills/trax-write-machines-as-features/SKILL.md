---
name: trax-write-machines-as-features
description: Use when a Trax app's state machines are written as Gherkin features and a lexicon (a features/ folder with a *.lexicon file, or an older hand-written glossary.json, a machines/ folder with *.ir.json, host.json, access.txt and glossary.json, a host calling ServeFeatures), or when the user wants behaviour written as scenarios rather than a Machine class. Covers writing and changing the lexicon and the .feature files, moving a hand-written glossary.json to a lexicon, the step dialect derivation reads (named people, owner's instances, staff on every owner's instances (Read by, Moved by), server steps, outcomes, time passing, time windows and lookups, child machines, view reads), decisions a decider makes (Decision, Decides) and trax machine eval, trax machine from-gherkin, run, missing, usage, explain and diagram, trax lexicon format, reviewing access.txt, fixing derivation and lexicon problems, the Reqnroll host bindings, and how each lexicon line maps to the IR, host.json, GraphQL and the C# builder.
metadata:
  internal: true
---

# Write Trax machines as features

In an app that does this, the behaviour of its machines lives in `features/*.feature` and one lexicon,
`features/<name>.lexicon`, and nowhere else. The lexicon says what the features' words mean, one keyword per line.
`trax machine from-gherkin` derives `machines/`: one `<machine>.ir.json` per machine, `host.json` (access, trains,
policies, views, provenance), `access.txt` (one line per grant) and `glossary.json` (the lexicon elaborated to the
JSON the engines read). The host serves
`machines/` with `ServeFeatures`. There is no machine class and no hand-written rule.

[Write machines as features](https://traxsharp.net/docs/statemachine/write-machines-as-features) is the how-to,
[Lexicon](https://traxsharp.net/docs/reference/lexicon) has every keyword, its block and its one form,
[Feature files](https://traxsharp.net/docs/reference/feature-files) has every step and every key of the derived files,
and
[How features become machines](https://traxsharp.net/docs/statemachine/how-features-become-machines) traces each
part to the IR, `host.json`, GraphQL and the C# builder. [mapping.md](mapping.md) is that trace as a lookup: what to
edit for a given change. [Serve features from the hub template](https://traxsharp.net/docs/statemachine/serve-features-from-the-hub-template)
lists what a `dotnet new trax-hub` host needs to serve them.

## First: is this app written this way

Look for a `features/*.lexicon` (or, in an app not yet moved, a hand-written `features/glossary.json`), a
`machines/host.json`, and `ServeFeatures("machines", ...)` in the host's `AddStateMachines`. With all three, every
change to a machine's behaviour is a change to the features or the lexicon. Without them the app's machines are C#
classes: use `trax-design-a-machine`.

An app with `features/glossary.json` and no lexicon predates the lexicon. `from-gherkin` refuses that directory
unless given `--glossary features/glossary.json`, which reads the JSON as it is. To move it, write the lexicon that
says the same thing, delete `features/glossary.json`, run `from-gherkin`, and compare the `machines/glossary.json` it
writes with the old file: the IRs, `host.json` and `access.txt` should not change. Ask the user before moving one.

A new machine can go either way. Write it as features unless it needs something only C# has: a delegate guard or
reducer, `RequiresPolicy`, `Anonymous`, `InvokedRunLimit`, or a timer whose duration a context field holds. Say
which, and why, before choosing C#. A child machine (`Spawns:`), staff who see and move every customer's instance
(`Read by:`, `Moved by:`), a time window (`was less than 30 days ago`), a value the server fetches (`Lookup:`) and a
decision a model makes (`Decision:`) are all features.

## Never edit machines/ by hand

`machines/` is output. `host.json` carries each IR's hash and the host refuses a pair that does not match, and
`from-gherkin --check` in CI fails on any file that differs from what the features derive, `glossary.json` included.
Change the features or the lexicon, then run `from-gherkin`. Never write a `glossary.json` by hand, and never put one
beside the lexicon: the CLI refuses the directory. The same goes for the client: `trax client` regenerates it from the host's
exported manifest (`trax-generate-a-client`).

## The loop

1. Change the lexicon first when a new word is needed: a state, a trigger, a guard, an outcome, a view, an actor.
   `trax lexicon format` lines its columns up.
2. Write or change the scenarios.
3. Derive, which also replays every scenario on what it derived and writes nothing if one fails:
   `trax machine from-gherkin --features features --out machines`
4. Read the problems, if any. Each names a file and line; a lexicon problem names its lexicon line and, for a
   misspelt keyword, the nearest one.
   [Problems derivation reports](https://traxsharp.net/docs/reference/feature-files#problems-derivation-reports) says
   what to change for the common ones. `trax machine explain --features features --scenario "<name>"` prints what
   derivation read from one scenario: its edges, guards, timers and policies, and which Then caused which.
5. Read the diff of `machines/access.txt`. Every added line is a new grant. Tell the user about each one in your
   summary, in words (`passengers may now check in on their own bookings`). A grant you did not mean is a scenario that
   shows the wrong person acting.
6. Run the features on the committed files: `trax machine run --features features --machines machines`.
7. `trax machine missing --features features` lists what the lexicon names and no scenario shows, each with a
   stub that is checked to derive clean. Use it before calling the work finished.
   `trax machine usage --features features --unused` lists the lexicon's phrases no step says, and
   `trax machine diagram --machines machines --format html --out board.html` draws the event-storming board, with the
   scenarios behind each sticky, for the user to review.
8. Run the host tests (below), regenerate the client if the IR changed, and commit `features/` and `machines/`
   together.

## The dialect

Derivation reads a fixed English shape. A step it cannot read is a problem, except a Then, which it treats as a step
about the UI and leaves alone. So a misspelled Then is skipped, not failed: run `trax machine run --strict`, which
fails on every Then it cannot read, and check that each Then you meant to be checked shows up in
`trax machine explain`.

- **Name people, never "I".** `Given Ada is a passenger`, then `Ada ...`. `her`, `his` and `their` mean the step's own
  person and nobody else.
- **A person acts on their own instance**, `When Ada checks in for her booking in seat "14C"`, unless their actor is
  under the machine's `Read by:` and the trigger's `Moved by:`: then `When Bo accepts Ada's return` (below). Nobody
  fires a system machine: `When check-in opens for the flight`, not `When Kit opens check-in for the flight`.
- **A step with no person is the server's.** `When Ada's booking misses the flight` makes `Miss` server-only. A trigger is
  either a person's or the server's, never both: use two triggers.
- **Quote every value.** `When Ada gives passport "X1234567" for her booking`. An unquoted value is part of the phrase.
- **Every When is followed by a Then about the instance it moved**, before the next When.
- **An outcome's first Then names the state it reached.** Every invoking state shows `done`, `failed` and
  `cancelled` somewhere.
- **A Then about another instance moving is a policy.** The trigger that policy fires also needs a scenario of its own
  showing it as a plain move (`Given the flight is scheduled` / `When check-in opens for the flight` / `Then the flight is open for check-in`).
- **Time passing is a timer:** `When 10 seconds pass` then a Then in a new state. `still` after time passing means
  the timer has not fallen due yet.
- **A refusal is** `Then Ada is told "..."` (a guard) or `Then Ada is not allowed` (her actor may never fire it). A
  trigger that is only ever denied is not served at all.
- **A view is read as** `Then Ada's bookings show status "Checked in"`. A view no scenario reads is not served.
- **No data tables, DocStrings or `*` steps.**

[How a scenario is read](https://traxsharp.net/docs/reference/feature-files#how-a-scenario-is-read) has the rest,
each with the message you get when it is broken.

## Rules that are security

These keep access closed. Do not work around them:

- A grant comes only from a scenario showing that actor doing it. Never add a scenario only to make a step pass if it
  also grants something; check `access.txt`.
- Do not give two actors overlapping roles to make one scenario pass. Derivation refuses a rule that would also admit
  an actor a scenario shows refused, and that refusal is correct.
- A system machine is read through a view, never fired by a person. If a person needs to change it, their own machine
  changes state and a policy moves the system machine.
- One person reads another's instance only through `Read by:` on the machine, and moves it only through `Moved by:`
  on that trigger. Each shows in `access.txt` as a `read by:` or `moved by:` line, and every such read and move is
  recorded. Do not route around them with a system machine a person can effectively drive, a custom rule, or a
  server-only trigger a train fires for the person: none of those shows who may act, and none is recorded.

## Lexicon syntax that is not obvious

- Every line starts with a keyword and has one form. There is no free text; a note goes after `#`. A keyword attaches
  to the nearest open block, so a machine's `Context:` lines go before its first `State:`.
- Phrases, labels and text values are quoted. Indentation is for reading only.
- The top level names `Actor:` lines, each with `Roles:` or `Any signed-in`, then `Machine:`, `View:` and
  `Decision:` blocks. `Constant: EmptyBoard is "...."` names a value, and `Type: Size` with `Values: "S", "M", "L"` (or
  `Has:` lines, one per field) names a type a field can be.
- A machine's `Started by: "has an order"` is the phrase that starts one, `Begins in:` its first state and
  `Starts with:` its first context. `Differential` alone has derivation write the IR's differential block from the scenarios, the corpus that
  holds the engines to each other.
- A trigger's context change is `Sets:`, or alone on its line `Keeps`, `Clears` or `Resets`, or
  `Reduces with: <reduction>` for a C# one.
- A field is `<name> is a <type>` with clauses after commas: `Input: seat is a string`,
  `Context: approved is a boolean, may be empty`. A field a line writes (`Sets:`, `Returns:`, `Stores:`) needs no
  `Context:` line; its type comes from what writes it, and it is never null unless `Context: <field> may be empty`.
- A rule is a sentence: `Guard: hasPassport when passport is not empty`, `Requires: total is more than 0`,
  `Outcome: "the shot misses" when result is "miss"`. `and` or `or`, never both in one line: a rule that needs both is
  a custom `Rule:`. [Rules](https://traxsharp.net/docs/reference/lexicon#rules) lists every comparison.
- A trigger phrase has `{subject}` where the instance goes and `{field}` for each input: `gives passport {passport} for
  {subject}`. A phrase that starts with `{subject}` happens to the instance, with no person.
- `Runs: <Train> in <State>` names the train's interface; a plain name needs `Trains in: <namespace>` at the top.
  `Input: memberId from the owner` (or `owner` in `Takes:`) gives the train the instance owner, set by the server. Use
  it whenever the train checks who it acts for.
- Under `Runs:`, `Example:` is what an in-memory run answers with where an outcome's `when` does not say, and
  `Stores:` copies an output field into context on every done outcome.
- Pass the train assemblies (`from-gherkin --trains bin/<Trains>.dll`, the same on `run`, `missing`, `usage` and
  `explain`) and `Takes:` and `Returns:` can be left out: they are read from the train's records, and a `Returns:`
  that disagrees is a problem.
- Two user machines of one owner that a policy joins need a `Link:`
  ([links](https://traxsharp.net/docs/reference/feature-files#links)): a context field on the target holding the
  source's id.

## Staff, time windows, lookups and child machines

Staff who see and act on every customer's instance, from the book's returns:

```text
Actor: staff "a staff member"
  Roles: Staff

Machine: order-return "return"
  Owned by: customer
  Read by: staff, support
  Trigger: Accept "accepts {subject}"
    Moved by: staff
```

```gherkin
Scenario: Staff accept a return the check could not decide
  Given Ada's return could not be checked
  When Bo accepts Ada's return
  Then Ada's return is being refunded
```

That derives these `access.txt` lines; name each in your summary:

```text
order-return Accept moved by: staff
order-return Accept: staff
order-return read by: staff, support
```

An actor under `Moved by:` must also be under `Read by:`, and names roles no owner holds. A reader who fires a trigger
not naming them on someone else's instance is refused, which a scenario shows with `Then Bo is not allowed`.

**A time window** is a guard on a date with a zone: `Guard: fresh when openedAt was at most 2 hours ago`, with
`was less than`, `was at most`, `was more than` or `was at least`, in days, hours, minutes or seconds. The server
reads its own clock; a scenario's clock starts at `2026-01-01T00:00:00Z` and moves with `When 2 hours pass`.

**A lookup** is a value the server fetches for the move rather than one the instance holds. The guard says
`lookup <name>`, and the machine says where it comes from, with the value an in-memory run reads instead:

```text
  Guard: inWindow when lookup orderedAt is absent or was less than 30 days ago
    Holds: "was ordered less than 30 days ago"
    Fails: "was ordered 30 days ago or more"
  Lookup: orderedAt from orderId, example "2026-11-20T12:00:00Z"
```

The host registers it beside `ServeFeatures` with `.Lookup("orderedAt", (Guid orderId, MachineLookupOwner owner, ...)
=> ...)`, reading the owner's data with `owner`, never the caller's. `Lookup: deliveredAt with Shop.Lookups.DeliveredAt`
binds an `IMachineLookup` class instead. A move that reads a lookup the host never registered fails, so register every
one the lexicon names ([Add guards, trains, timers, policies and views](https://traxsharp.net/docs/statemachine/write-machines-as-features#add-guards-trains-timers-policies-and-views)).

**A child machine** is a state that starts another machine of the lexicon and waits for it:
`Spawns: parcel in Shipping`, then `Outcome:` lines `when it is done`, `when it fails` and `when it is called off`. The
child marks the states it ends in, `State: Arrived "has arrived" ends` and `State: Lost "is lost" fails`, and the
parent's state holds its id in a context field `parcelId`, a uuid that may be empty. A state that spawns runs no train.

## Decisions

A decision is a question a decider (a model, or a rule table) answers when an instance enters a state, with every
answer it may give declared. Write it in the lexicon, not in a C# train, when the app is written as features. The
SupportDesk sample's:

```text
Decision: ticket-route "Which team should handle this support ticket?"
  About: message
  Option: Refund    "The customer wants their money back for something they paid for." at 0.7 costly
  Option: Escalate  "Something is broken or unsafe: an outage, lost data, a break-in to an account or a legal threat."
  Option: SelfServe "A how-to question the help centre already answers."
  At least: 0.5
  Eval: at least 0.8
  Decided by: support-model

Decides: ticket-route in Triaging
  Outcome: "the ticket goes to refunds"  when Refund and context refund is at most 200
  Outcome: "the ticket goes to a person" when Refund
  Outcome: "the ticket is escalated"     when Escalate
  Outcome: "the ticket gets an article"  when SelfServe
  Outcome: "the triage is unsure"        when unsure
  Outcome: "the triage fails"            when it fails
  Outcome: "the triage is called off"    when it is called off
```

- `About:` is the one context field the decider is given. `Option:` says what an answer means in quotes, since the
  decider judges by the words. `… yes or no` after the question asks a yes or no; `… on a scale` with `Level:` lines,
  lowest first, asks a score.
- `at 0.7` is that answer's bar and `At least:` the bar for the rest; an answer under its bar is unsure.
  `Refuses to guess` makes an unsure answer fail instead, and then the decision has no `when unsure` outcome.
- **A `costly` answer is taken only where the context agrees:** its first outcome has a rule on another context field,
  and a later one catches the same answer when that rule fails. A bar is not a guard; the text can talk a model into
  any confidence.
- `Decided by:` names the key of the `IDecider` the host registers (`default` without it), never an endpoint.
- A scenario reaches the decision and names an outcome in a When (`When the ticket goes to a person`). In CI nobody is
  asked: that When answers it, so the features prove the routing.
- `trax machine eval --features features --endpoint http://127.0.0.1:8080/v1/decide --model jev-1.13.0` asks a live
  decider every such case and writes `<name>.answers` beside each feature; commit them. `--decider bin/<App>.dll`
  asks an `IDecider` class from an assembly you built instead. `trax machine eval --features features --check` and
  `from-gherkin --check` fail when an answer is stale or the decision's accuracy is under `Eval: at least`. The
  endpoint comes from the command line only, and one that is not loopback needs `--allow-remote`: say so before
  sending the features' text anywhere.

A decision in a C# train, outside features, is `trax-write-a-decider`.
[Add a decision](https://traxsharp.net/docs/statemachine/write-machines-as-features#add-a-decision) and
[Under Decision:](https://traxsharp.net/docs/reference/lexicon#under-decision) have every rule.

## Testing

- **In memory:** `trax machine run`, or `FeatureMachines.Run` from a test. It answers as the host does, access
  included, and is fast. Tags, names and `file:line` select scenarios.
- **Against the host:** reference `Trax.StateMachine.Gherkin.Reqnroll` in a Reqnroll test project, include the feature
  files, and call `TraxFeatures.Configure` from a `[BeforeTestRun]` hook with the host in the test process, the
  `Glossary` of `Lexicon.ReadDirectory("features", [typeof(<a train>).Assembly])`, and a credential per person per
  scenario. Copy `features/*` to the test output so the lexicon is there. Set `Manifest` to the host's exported client manifest when the host requires
  persisted operations, so every step goes by its persisted id. A machine feature needs no step code.
  [Feature bindings](https://traxsharp.net/docs/sdk-reference/statemachine-api/feature-bindings) has the options.
- **Other specs** (scheduling, auth, anything that is not a machine) go in `specs/`, which derivation does not read.
  Their own steps are registered with `o.Given/When/Then(pattern, step)` in `TraxFeatures.Configure`, never with
  Reqnroll's `[Given]` attributes, which would be ambiguous with the binding that matches every step.
- Tag a scenario `@host` when it needs a real handler (a custom rule, a reduction or an effect): an in-memory run
  skips it and the host runs it. No other tag means anything to Trax.
- Set `REQNROLL_TELEMETRY_ENABLED=0` where the tests build and run.

## Known mistakes

- Editing `machines/*.json`, `machines/glossary.json` or `access.txt` by hand. The host or CI refuses it.
- Writing a hand-made `features/glossary.json` beside the lexicon. The CLI refuses the directory; delete it.
- Writing a Then no lexicon phrase reads and assuming it was checked.
- Copying `machines/` into the build output was forgotten: `ServeFeatures("machines")` reads from the application's
  base directory.
- A state that invokes a train with no scheduler on this host or another sharing the database: the run stays queued
  and the instance waits. `AddScheduler()`, `AddJunctionProgress()` and a relational provider are required, as for
  any invoking machine.
- Policies on `UseInMemory()`: refused, since InMemory has no transaction to queue a policy's fire in.
- A design that needs one policy to land before another: the host runs each policy and each invoked train on its own,
  in no fixed order, while `trax machine run` plays them in the Thens' order. `from-gherkin` warns about it.
- An invoked train's integer output in `Returns:` with no range: the host checks the IR against the train and
  refuses to start until `minimum`/`maximum` match the CLR type. Pass `--trains` and leave `Returns:` out, so the
  output is read from the record.
- A long timer tested against the host: on the host time passes on the wall clock, so keep host scenarios to seconds
  and leave long timers to the in-memory run.

## Next

- The full map of what becomes what: [mapping.md](mapping.md).
- Serve and secure the host: `trax-expose-over-api`. Generate the frontend's client: `trax-generate-a-client`.
- A machine that needs C#: `trax-design-a-machine`.
