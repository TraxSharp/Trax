# What to edit, and where it shows

Each row is a change a user asks for, what to write in the lexicon and the features, and what `from-gherkin` then
changes (besides `machines/glossary.json`, which moves with every lexicon change). Check the last column in
the diff after deriving: if something else moved, a scenario says more than you meant.

## Changes

| To | Write | Then changes |
| --- | --- | --- |
| Add a state | `State: <Name> "<phrase>"` under the machine, and a scenario that reaches it | the IR's `states`, the client's state enum |
| Let an actor do something new | `Trigger: <Name> "<phrase>"`, and a scenario where a person of that actor fires it on their own instance | IR transition and `triggers`, `host.json` `triggers.<T>.roles`, a new `access.txt` line, a new mutation |
| Make something happen with no person | a phrase starting with `{subject}` (or a system machine's phrase), fired by no one in its scenario | IR transition and `triggers`; `host.json` `triggers.<T>.server: true`; `access.txt` `the server only`; no mutation |
| Take input with a trigger | `Input: <field> is a <type>` under the trigger, `{field}` in the phrase, `Sets: <field>`, and a quoted value in the step | IR `inputs.<T>`, the mutation's `input` |
| Refuse a move with a message | `Guard: <name> when <rule>` with `Holds:` and `Fails:`, a scenario where it holds and one where it fails with `Then Ada is told "..."` | the IR transition's `guard` and `guardMessage` |
| Refuse one move for several reasons, each with its own message | `Guarded by: <first>, <next>` under the trigger, in the order they are tried, and for each guard a scenario refused because it fails, with `Then Ada is told "..."` | the IR transition's `guard`, `guardMessage` and `checks` |
| Forbid an actor | a scenario with `Then Ada is not allowed`, and no scenario where that actor fires it | the trigger left out for that actor; if no actor fires it, left out entirely and `access.txt` says `nobody` |
| Wait, then move | `When <n> <unit> pass` then a Then in the new state | IR `timers` (`<State>.after`) |
| Run work in a state | `Runs: <train> in <State>` with `Takes:`/`Input:`, `Returns:` (both optional with `--trains`) and an `Outcome:` per phrase, and scenarios for done, failed, cancelled | IR `outcomes`; `host.json` `invokes`; the train is found by its interface's full name in the assemblies given to `ServeFeatures` |
| Give the train its caller | `Input: <field> from the owner` under `Runs:` | `host.json` only; the server sets it |
| React in another machine | a Then about the other instance after the When, and a scenario showing that trigger as a plain move | the target's transition, server-only; `host.json` `policies` |
| React in another machine of the same owner | as above, plus `Link: "<phrase>" to <source> by <field>` on the target | the policy is `linked`, through the link's field |
| Let staff see and act on every customer's instances | `Read by: <actor>` on the machine, `Moved by: <actor>` under each trigger they fire, and a scenario where `Bo` fires it on `Ada's` instance | `host.json` `readBy` and the trigger's `movedBy`; `access.txt` `read by:` and `moved by:` lines; each such read and move recorded |
| Refuse a move outside a time window | `Guard: <name> when <field> was less than 30 days ago` (`was at most`, `was more than`, `was at least`; days, hours, minutes, seconds) on a date with a zone, with `Holds:`/`Fails:` and a scenario for each | the IR transition's `guard`, an `age` rule |
| Check a value the instance does not hold | `Lookup: <name> from <field>, example "<value>"` (or `with <IMachineLookup>`), `lookup <name>` in a guard, and `.Lookup("<name>", ...)` registered beside `ServeFeatures` | the IR rule reads the lookup; `glossary.json` `lookups`; the twin leaves the move to the server |
| Start a child machine and wait for it | `Spawns: <machine> in <State>` with `Outcome:` lines `when it is done`, `when it fails`, `when it is called off`; `ends` or `fails` on the child's final states | IR `outcomes` of the state; `host.json` `invokes.<State>.spawns` |
| Route by what a model decides | `Decision:` with `About:`, `Option:` (or `Level:`), `At least:`, `Eval:`, `Decided by:`; `Decides: <decision> in <State>` with an `Outcome:` per answer, `when unsure`, `when it fails`, `when it is called off`; a scenario per outcome | IR `outcomes` that name answers only through their rules; `host.json` the decision on the state's invoke; nothing in `access.txt` |
| Check the decider itself | `trax machine eval --features features --endpoint <url> --model <model>`, then commit the `<name>.answers` files | `<name>.answers` beside each feature; `from-gherkin --check` fails when they are stale or under `Eval: at least` |
| Shared state everyone reads | `Machine: <id> "<name>"` with `System` or `System at: <key>`, moved only by policies and timers, and a view over it | `host.json` `owner: { "system": ... }`; the host starts its instance |
| One system instance per key | `System keyed by: <field>, ...`; host code starts and moves each one | no view, policy or person may touch it |
| Let a reader see fields | `View: "<name>"` with `Reads:`, `Field:` and `Label:` lines, and a scenario `Then Ada's <view> show(s) <field> "<value>"` | `host.json` `views` with its readers; `views { ... }` in GraphQL; `views.g.ts` |
| Run a once-only side effect | `Effect: <ISnapshotEffect interface>` under the trigger; its owner sends it with no input | IR trigger with `keyPrefix`; `host.json` `effects` |
| Use a rule or reduction the vocabulary lacks | `Rule:` or `Reduction:` with a C# type and an `example`; tag scenarios needing the real handler `@host` | IR `custom` by name; `host.json` `handlers` |
| Change a machine with stored instances | bump the machine's `Version:` and add a `Migrates from: <n> with <IMachineMigration>` per older version | IR `version`; `host.json` `migrations` |

## A lexicon line, by where it goes

| Lexicon | IR | host.json | C# builder |
| --- | --- | --- | --- |
| `Owned by:` | | `owner: "user"`, `start`, `read` | user-owned (the default) with `Start(s => s.Requires(...))`, `Get`, `Watch`, `Discard` |
| `Read by:`, a trigger's `Moved by:` | | `readBy`, `triggers.<T>.movedBy` | none |
| `System`, `System at:`, `System keyed by:` | | `owner: { "system": ... }` | `SystemOwned()` |
| a machine's `Version:`, `Migrates from:` | `version` | `migrations` | `Version(n)`, `MigrateFrom(n, ...)` |
| `Begins in:` (or the first `State:`), `Starts with:` | `initialState`, `initialContext` | | `StartsAt(state, () => ...)` |
| `Context:` and the fields lines write, a state's own `Context:` | `context` | | `In(state).Context<T>()` |
| `committed` on a `State:` line, a state's `Requires:` | `committedStates`, `invariants` | | `Committed()`, `Requires(rule)` |
| `Trigger:` with `Input:` and `Sets:` | `triggers`, `inputs`, transitions | `triggers` rules | `On(trigger).WithInput<T>().Reduce(...).To(state)`, `.Requires(role)` |
| `Guard:` | a transition's `guard`, `guardMessage` | | `.When(rule).Because("...")` |
| `Also guarded by:`, or a second guard on `Guarded by:` | a transition's `checks` | | a further `.When(rule).Because("...")` on the same transition |
| `Runs:` and its `Outcome:` lines | `outcomes` | `invokes` | `In(state).Invokes<TTrain, TIn, TOut>(...)`, `OnDone`, `OnFailed`, `OnCancelled` |
| `Spawns:` and its `Outcome:` lines, `ends`/`fails` on a `State:` | `outcomes` | `invokes.<State>.spawns` | `In(state).Spawns(...)`, `Ends`, `Fails` |
| `Decision:`, `Decides:` and its `Outcome:` lines | `outcomes` | the decision on `invokes.<State>` | `IDecideTrain` invoked by the state |
| `Lookup:` | the rule's `lookup` | | `Lookup("name")` in a rule, `AddStateMachines(o => o.Lookup(...))` |
| (time passing) | `timers` | | `In(state).After(delay).GoTo(target)` |
| `Rule:`, `Reduction:` | `custom` | `handlers` | `CustomGuard`, `CustomReducer` |
| `Effect:` | the trigger's key prefix | `effects` | `.RunsOnce<TEffect>(keyPrefix)` |
| `Link:` | | a `linked` policy's `link` | none |
| `View:` | | `views` | none |
| (a Then moving another instance) | | `policies` | none |

## How to read access.txt

```
@passenger: roles passenger         an actor and the roles that make a caller one
booking start: passenger            who may start one of their own
booking read: passenger             who may read their own
booking CheckIn: passenger          who may fire CheckIn on their own
booking Miss: the server only       no client may fire it
booking Board: nobody               every scenario denies it, so it is not served
view departures: agent, passenger   who may query the view
```

An actor marked `(no scenario)` is admitted by a rule's roles without any scenario showing it. That is a role design
to fix, not a grant someone asked for.
