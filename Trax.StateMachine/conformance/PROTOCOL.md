# The conformance runner and its testee protocol

`run.mjs`, in this directory, turns every case in `machines/` and the tables beside it into requests, sends them to one
engine, the **testee**, and compares what it answers with what the case expects. An engine in any language joins by
implementing the testee side of this protocol over its public API, not over its internals, so a bug in how a binding
marshals a value is caught too. Only codes and wire bytes are compared; messages are never sent.

## Running it

From `Trax.StateMachine/`:

```bash
node conformance/run.mjs --testee node ts/tools/conformance/testee-ts.mjs   # spawn a testee command
node conformance/run.mjs --stdio                                            # be spawned by one
```

The runner and `kit.mjs` use only node's own modules, so they run without an `npm ci`.

With `--testee`, the runner starts the command and talks to it over the command's stdin and stdout. With `--stdio`,
the roles on the pipes are reversed: the runner writes requests on its own stdout and reads answers on its stdin, so a
test in another language (the C# `ConformanceRunnerTests`) can start the runner and answer from inside its own
process. Either way the runner writes its report on stderr and exits 0 when every case passed or failed as the
testee's expected failures list it, 1 otherwise.

`--only <prefix>` runs the cases whose name starts with the prefix, and every `load`. A prefix no case has is an error
(exit 2), not an empty pass.

`--name <testee>` names the testee, for its expected failures (below): lowercase letters, digits and hyphens, the
language's folder name (`ts`, `dotnet`, `rust`). The report ends `N of N cases passed, k expected failures.`, where N
leaves out the cases the list excused.

## Expected failures

An engine in a new language joins the kit before it passes all of it. The cases it does not pass yet are listed in
`expected-failures/<testee>.json`, which the runner reads when it is run with `--name <testee>`. Without `--name`, or
with no file of that name, nothing is excused; `ts`, `dotnet` and `rust` have none.

```json
[
  { "prefix": "vault/", "reason": "custom rule handlers are not bound yet", "code": "error" },
  { "case": "plan/a-depth-limit-reached-is-exceeded", "reason": "the planner's depth limit is not built yet" }
]
```

An entry names one case (`case`), or every case whose name starts with `prefix`, and says why in `reason`. It may name
the `code` the case fails with: the answer's `reason` or `code`, `unsupported`, or `error` for an `error` answer, which
every case of a machine that did not load also counts as. A case's name is the one the report prints after `FAIL`:
a fixture's or a vector's own name, and for a differential case its state, its trigger and the first 12 hex digits of
the SHA-256 of what it sends, so a corpus regenerated with a case added keeps every other name.

The list can only shrink. The run fails (exit 1) when a case fails that no entry names, when a listed case passes
("listed as failing but passed; remove" the entry), when a listed case fails with another code than its entry names,
when an entry names no case of the kit (one `--only` leaves out included), and when two entries name one case. A file
that is not an array of such entries, or an entry with no `reason`, stops the run (exit 2).

A list is for what a language has not built yet, and shrinks as it is built. It is not the client kit's allowlist of
what a client lacks (`client/PROTOCOL.md`, "What a client may lack"), which is for what a platform cannot give a client
and stays as long as the platform does.

## The protocol

One JSON object per line, UTF-8, in both directions. A line ends at `\n` and nowhere else: JSON.stringify writes
U+2028 and U+2029 literally inside a string, so a reader that also breaks lines there (node's readline does) cuts a
request in two. The runner sends a request and waits for its answer before
sending the next, so a testee may answer synchronously. Every request has an `id` and an `op`; the answer carries the
same `id`. A testee answers an `op` it does not implement with `{ "id", "unsupported": true }`, which fails that case.

**`load`** gives the testee a machine to serve under `machine`, as its IR. A testee that builds machines from an IR
builds it; one that only has machines compiled in checks that the IR is the one its machine exports, and answers
`error` when it is not.

```json
{ "id": 1, "op": "load", "machine": "turnstile", "ir": { ... } }
{ "id": 1, "loaded": true }
{ "id": 1, "error": "the turnstile this engine has exports a different IR" }
```

A testee that builds machines from an IR binds two handlers to every machine it loads: a custom guard named `throws`,
which throws (panics, in Rust), so a case can pin `INTERNAL_ERROR`, and a custom reduction named `nests`, which sets the
context member `deep` to 600 arrays nested one in another, built in memory, so the `deep` machine can pin that a
reduction's context nested more than 512 deep (the planner's limit, below) is refused as `INVALID_CONTEXT`. It binds no
other handler, so every other custom rule is one the engine cannot evaluate: a guard that does not hold, a reduction
that keeps the context, a state requirement that fails except on a snapshot the server sent. The `vault` machine pins
that. A testee whose machines are compiled has every handler bound, so for `vault` it checks the IR against its
compiled machine and then serves it from the IR, with only the kit's two handlers bound, as an IR testee does.

Some loads must be refused: the IRs in `unreadable-ir/cases.json` each name one construct no engine knows (a rule, a
reduction, a field type, a comparison or a rule source), one field no engine holds (a field, a rule's path or a set
step's source named `__proto__`, `constructor` or `prototype` in any segment), a transition with `checks` and no
`guard` and `guardMessage` before them, an `age` rule whose duration no engine reads (a month or a year), an `age` rule or a rule
that reads a lookup in a state's requirement or a field's constraint (those hold at any time, so they cannot read what
belongs to one move), or
an `irFormat` past the newest or
before the oldest format the engines read, or nest more than 512 deep: for a case with `"tooDeep": "ir"` the testee
sets the IR's `initialContext` member `deep` to 600 arrays nested one in another before it builds the machine. A testee
that builds machines from an IR answers each with `error`. Any `error` passes, since the message is the engine's own;
`loaded` fails. A testee that only has compiled machines answers `error` because it has no machine of that name, which
passes but proves nothing: a compiled machine's rules are types in its language and cannot name an unknown construct,
so these cases hold the engines that read IRs.

**`advance`**, **`outcome`** and **`timer`** apply a trigger to a snapshot through the entry point that owns it: a
client's trigger through advance, an invoked train's outcome (`Fetching.done`) through the outcome path, a state's
timer (`Review.after`) through the timer path. `snapshot` is an object (`machine`, `version`, `state`, `context`);
`input` is absent or `null` when the trigger takes none. The answer is the canonical wire after the step, or the
refusal code. A case may send a trigger through an entry point that does not own it, to pin the refusal
(`OUTCOME_BOUND`, `TIMER_BOUND`, `NO_TRANSITION`). `tooDeep`, when given, is `input` or `context`: the testee builds
600 arrays nested one in another, in memory, and steps with them as the input, or as the context member `deep`. Every
engine refuses either before it looks at anything else, as `INVALID_INPUT` or `INVALID_CONTEXT`. `now`, when given on
an `advance` or an `outcome`, is the time of the move, a date-time with a zone, which an `age` rule reads; without it an
`age` rule counts as a custom rule with no handler, failed, as a twin with no clock would count it. `lookups`, when
given, is an object of the values the server's named lookups gave for the move, which a rule with `"source":
"lookup"` reads by name; a rule that reads a lookup the request does not give counts as failed in the same way.

```json
{ "id": 2, "op": "advance", "machine": "turnstile", "snapshot": { ... }, "trigger": "Coin", "input": { "coin": "quarter" } }
{ "id": 2, "outcome": "transitioned", "wire": "{\"machine\":\"turnstile\",...}" }
{ "id": 2, "outcome": "rejected", "reason": "GUARD_FAILED" }
```

**`rehydrate`** reads stored text as a snapshot of `machine`. With `"fromServer": true` it reads a snapshot the server
sent, which counts a custom state requirement with no handler as passed; a testee whose engine has every handler bound
reads it as any other. The answer is the snapshot's canonical wire, or the refusal code.

```json
{ "id": 3, "op": "rehydrate", "machine": "turnstile", "text": "{\"machine\":\"turnstile\",...}" }
{ "id": 3, "result": "ok", "wire": "..." }
{ "id": 3, "result": "error", "code": "MALFORMED" }
```

**`serialize`** writes a snapshot object of `machine` as canonical wire, without validating it.

```json
{ "id": 4, "op": "serialize", "machine": "checkout", "snapshot": { ... } }
{ "id": 4, "wire": "..." }
```

**`canonical`** writes the snapshot `{ "machine": "m", "version": 1, "state": "S", "context": <context> }` as
canonical wire, for the vectors in `canonical-wire.json`. The context is given as JSON text in `context`, or, for a
string no JSON parser carries (a lone surrogate), as UTF-16 code units: `stringUnits` is the context
`{ "s": <string> }`, `keyUnits` the context `{ <string>: 1 }`.

```json
{ "id": 5, "op": "canonical", "context": "{\"n\":1e21}" }
{ "id": 5, "wire": "{\"machine\":\"m\",\"version\":1,\"state\":\"S\",\"context\":{\"n\":1e+21}}" }
```

**`plan`** finds the events that take `snapshot` of `machine` to the state `target` with the page's fields applied:
what a client sends to bring the server to where a page that ran ahead of it is. `fields` is the event that writes the
page's fields (`trigger` and its `input`, where a null `input` is none), or null; `navigation` is the triggers,
without input, that move between states; `maxDepth` is the longest plan to look for, twice the machine's states when absent. `tooDeep`, when given, is
`input` or `context`: the testee builds 600 arrays nested one in another, in memory, and plans with them as the fields
input, or as the context member `deep`. No reader need take a text nested that deep, so the kit cannot send one.

```json
{ "id": 6, "op": "plan", "machine": "wizard", "snapshot": { ... }, "target": "Review",
  "fields": { "trigger": "Update", "input": { "name": "Ada", "email": "ada@example.com" } }, "navigation": ["Begin", "Next", "Back"] }
{ "id": 6, "result": "plan", "events": [{ "trigger": "Begin" }, { "trigger": "Update", "input": { ... } }, { "trigger": "Next" }] }
{ "id": 6, "result": "unreachable" }
{ "id": 6, "result": "exceeded" }
{ "id": 6, "result": "undetermined", "trigger": "Skip", "events": [] }
{ "id": 6, "result": "invalid", "trigger": "Send" }
{ "id": 6, "result": "invalid", "code": "INVALID_CONTEXT" }
```

Every engine answers the same plan, so the search is fixed:

- **Invalid first.** A fields input or a snapshot's context whose arrays and objects nest more than 512 deep (the
  outermost counting as one, so a context's members start at two) answers `invalid` with `code` `INVALID_INPUT` or
  `INVALID_CONTEXT`, input first, before anything copies or compares it. Then a `target` that is not a state answers
  `invalid` with `target`. Then the fields trigger, then each
  navigation trigger in order: one no transition of the machine fires on (one the IR declares and no transition uses
  among them), one bound to the effect, an outcome, a timer, or a navigation trigger equal to the fields trigger
  answers `invalid` with that `trigger`.
- **Wires without nulls.** Wherever the search compares wires, it compares them with every context member whose value is
  null removed, at every depth: a host omits such members, so a snapshot it confirmed never carries them.
- **The goal.** A snapshot is the goal when its state is `target` and, with `fields` given, advancing it by the fields
  event transitions to the same wire. A fields event the target state refuses, or one that rests there on a custom rule
  the engine holds no handler for, never reaches the goal.
- **Breadth first, in the caller's order.** From each snapshot the edges are tried in a fixed order: the fields event
  first, then `navigation` as given, each through `advance`; a trigger `navigation` lists more than once is tried
  once, where it is first listed. A refused edge is skipped. A snapshot whose wire was seen
  is not visited again. The start is the goal test's first case; after it, each new snapshot is tested as it is
  reached, and the first that is the goal ends the search with the events on its path. A plan never depends on the
  order an engine lists its transitions in.
- **Depth.** A snapshot reached by `maxDepth` events is not expanded, and the search answers `exceeded` rather than
  `unreachable` when it ends without a plan after leaving one unexpanded, or with a snapshot still waiting after 10 000
  expansions (one that runs out of snapshots at exactly 10 000 is `unreachable`).
- **Custom rules.** An edge whose transition rests on a custom rule the engine holds no handler for (a custom guard, a
  custom reduction, or a custom requirement of the state it enters) is not tried. The first such edge the search meets
  is kept: when the search ends without a plan, the answer is `undetermined` with that `trigger` and `events`, the
  path to the snapshot it leaves from, even when a limit was also reached. A client sends those, then that event
  unpredicted (with the fields input when it is the fields trigger), and plans again from the answer. From a target
  where the fields event rests on such a rule, the answer is `undetermined` on the fields trigger with no `events` for
  as long as the client asks; a client that has just had the host confirm that event there is done
  (`client/PROTOCOL.md`, `sync`).

**`end`** is the last request. The testee answers `{ "id" }` and exits.

## What the runner sends

| Source | Requests |
| --- | --- |
| `machines/<m>/<m>.ir.json` | `load` |
| `machines/<m>/differential.json` | one `advance`, `outcome` or `timer` per case, and per given of a `noTransition` state and trigger, by the trigger's kind in the IR (see below) |
| `machines/<m>/fixtures/advance/*.json` | `advance`, `outcome` or `timer` by the trigger's kind, or the fixture's `op`, which sends a trigger through another entry point; its `tooDeep` goes into the request |
| `machines/<m>/fixtures/rehydrate/*.json` | `rehydrate`, with the fixture's `fromServer` |
| `machines/<m>/wire-handoff.json` | `serialize` |
| `conformance/strict-input/` | `load`, then one `advance` per case |
| `conformance/plan/` | `load` of each machine its cases plan over, `wizard.ir.json` first, then one `plan` per case in `cases.json` |
| `conformance/unreadable-ir/cases.json` | one `load` per case, which must be refused |
| `conformance/values/` | `load` of `hostile.ir.json`, then one `rehydrate` per `stored` context and per `text`, and one `advance` per `input`, in `hostile.json` |
| `conformance/found/cases.json` | per case, a `load` of its IR as `found/<name>`, then its requests to that machine |
| `conformance/canonical-wire.json` | `canonical` |

## The differential corpus

`machines/<m>/differential.json` is written by the TypeScript engine (`enumerate` and `serializeCorpus`, run by
`ts/tools/generate-corpus.mjs` and `trax machine generate --corpus-out`) and replayed by every engine: the C#
`CorpusReplay`, and the TypeScript and Rust engines through this runner. It is format 2:

```json
{
  "format": 2,
  "machine": "turnstile",
  "version": 1,
  "generated": "GENERATED differential corpus. ...",
  "givens": {
    "5d1b0c6e2a47": {"state":"Locked","context":{}}
  },
  "noTransition": {
    "Locked": ["Push"]
  },
  "cases": [
    {"given":"5d1b0c6e2a47","trigger":"Coin","reason":"INVALID_INPUT"},
    {"given":"5d1b0c6e2a47","trigger":"Coin","input":{"coin":"quarter"},"wire":"{\"machine\":\"turnstile\",...}"}
  ]
}
```

- **`givens`** holds every snapshot the corpus starts from once, keyed by the first 12 hex digits of the 64-bit FNV-1a
  of its canonical wire, in the IR's state order and then by wire. Its machine and version are the corpus's own.
- **`cases`** holds one case per line: the given's key, the trigger, the `input` when there is one, and either `wire`
  (it transitioned, to that canonical wire) or `reason` (it was refused with that code), never both. They are ordered
  by given, then trigger in the IR's order (its triggers, then outcomes, then timers), then sample, so a renamed state
  or trigger edits its lines in place.
- **`noTransition`** lists, per state, the triggers the IR has no edge for out of it (no transition, no outcome of
  its invoked train with an edge, not its timer) and that answered `NO_TRANSITION` for every given and input. A
  replayer fires each of them with no input from every given in that state and expects `NO_TRANSITION`. Where an edge
  exists the answer can depend on the context (an outcome output no `OnDone` edge accepts is `NO_TRANSITION` in one
  context and a transition in another), so those cases stay in `cases`, one per given and input.

A replayer refuses a corpus whose `format` is anything but 2, or missing, and one whose case names a given it does not
hold or carries both or neither of `wire` and `reason`: it fails rather than replaying part of it. A corpus of the
earlier format (no `format`, a `given` snapshot in every case) is regenerated, never read.

## Fuzzing the engines against each other

`fuzz.mjs`, beside the runner, generates requests from a seed and sends each to two or more testees over this protocol,
with no expected answers: it fails on the first answer that differs between them, shrinks the request to the smallest
that still differs, and prints it with the seed and each testee's answer. It loads every machine the kit holds first,
then steps them from the snapshots every testee agreed on, rehydrates mutated stored text, serializes, plans and writes
canonical wire, with hostile numbers, number text, strings and keys. `--irs` adds small random machines the IR schema
accepts, which only testees that build machines from an IR can load. A seed replays the same run for as long as the
testees agree. Only the answer counts; an `error` counts as one, whatever its message, but only a `load` may answer
one: every other op is total and answers a refusal as a value, and the generator builds no case that asks for an error,
so an `error` to any other op fails the run even when every testee answers one.

```bash
node conformance/fuzz.mjs --seed 1 --cases 400 --irs \
  --testee rust/target/release/trax-state-machine-testee --testee node ts/tools/conformance/testee-ts.mjs
```

`--stdio` makes the process on the fuzzer's own stdin and stdout one more testee, as with `run.mjs`: the C#
`FuzzTests` answer from inside their process, against the TypeScript testee, with the compiled machines and with
machines built from random IRs. CI runs a few hundred cases from fixed seeds. A long run takes more cases and other
seeds, and a difference it finds becomes a case in `found/cases.json`, with the answer the engines must agree on:

```bash
for seed in 1 2 3 4 5; do
  node conformance/fuzz.mjs --seed $seed --cases 20000 --irs \
    --testee rust/target/release/trax-state-machine-testee --testee node ts/tools/conformance/testee-ts.mjs
done
# from dotnet/, the C# engine against the TypeScript one
TRAX_FUZZ_SEED=3 TRAX_FUZZ_CASES=20000 dotnet test tests/Trax.StateMachine.Tests --filter "FullyQualifiedName~FuzzTests"
```

`machines/turnstile/migration.json` is not sent: it migrates from a v1 to a v2 machine that has no IR, so each engine
replays it in its own tests.
