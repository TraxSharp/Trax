# The lexicon

The lexicon is the file people write to say what their features' words mean. Trax elaborates it to the glossary
(`glossary.schema.json`, version 1), filling in everything that follows a rule, and writes that glossary beside the
IRs, where it is committed and checked like any other derived file (`Trax.Docs/adr/0059`). This page is the grammar.
The reader is `Lexicon.Read` in `Trax.StateMachine.Gherkin`; `formats/lexicon/` holds the cases it is held to.

The lexicon is a .NET-only format. It has no JSON Schema and no TypeScript reader: every engine reads the glossary,
and only the .NET tooling writes it.

## Lines

- A lexicon is one file per features directory, named `<anything>.lexicon`. It may hold any number of machines; a
  second lexicon in the directory is a problem, and so is a `glossary.json` beside it, since the glossary is derived
  and written beside the machines.
- `Version: 1` is its first line: notes and blank lines may come before it, nothing else.
- Every line starts with a keyword from the closed set below. A line that does not is a problem, with the nearest
  keyword suggested (`Outcom:` → `Outcome:`). There is no free text: a note goes after `#`.
- Whitespace outside quotes never matters. Indentation, tabs and lined-up columns are for reading only, and a
  keyword's colon may be written against the word after it (`Version:1`).
- Phrases, labels, names of views and text values are quoted. Inside quotes, `\"` is a quote, `\\` a backslash and
  `#` is text; any other backslash is a problem, and so is a lone surrogate anywhere on a line.
- A keyword belongs under one kind of block, and attaches to the nearest one still open, closing every block opened
  after it. So a machine's `Context:` lines come before its first `State:`: after one, `Context:` belongs to that
  state.
- Each keyword has one form, given in the tables. A line not in it is a problem naming the form.
- A name, phrase or outcome is defined once; a second definition names the first one's line.
- Nothing is skipped and nothing is read in part. A lexicon with any problem gives no glossary, and every problem
  names its line, including the ones the glossary reader and derivation find later: they are mapped back to the line
  that wrote the key.

## Keywords

### Top level

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Version:` | `Version: 1`, first | `version` |
| `Trains in:` | `Trains in: Bakery.Trains` | the namespace of every train a `Runs:` line names without a dot |
| `Actor:` | `Actor: customer "a customer"` | `actors.customer.noun` |
| `Constant:` | `Constant: EmptyBoard is "...."` | nothing: a value used by name in `Sets:`, `Example:` and `Starts with:` |
| `Type:` | `Type: Square` | nothing: a type a field names (`is a Square`) |
| `Machine:` | `Machine: answer-sheet`, or `Machine: shop "the shop"` | `machines.<id>`; its noun (or a system machine's name) is the id with hyphens as spaces unless quoted |
| `View:` | `View: "the shop sign"` | `views.<name>` |
| `Decision:` | `Decision: ticket-route "Which team should handle this ticket?"`, `… "<question>" yes or no`, `… "<question>" on a scale` | `decisions.<id>`, `kind` `choice`, `yesNo` or `score` |

### Under `Actor:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Roles:` | `Roles: Clerk, Manager` | `roles` |
| `Any signed-in` | alone on its line | `anyAuthenticated: true` |

An actor has one of the two, and is refused with both.

### Under `Type:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Values:` | `Values: "S", "M", "L"`, or a range: `Values: A to J, each followed by 1 to 10` | a string field with that `enum` (`A1` … `J10`) |
| `Has:` | `Has: postcode is a string, may be empty`, one per field | an object field with those `fields` |

A type is one or the other. A range is two letters from `A` to `Z` (or `a` to `z`) or two whole numbers, the first not
after the last, and a `Values:` line gives at most 1000 values, its two ranges multiplied. A record that contains
itself, directly or through another type, is a problem at the `Has:` line: it has no end, so hold an id instead. A
type is written out in place wherever a field names it, so one that writes more than 10000 fields that way, every type
it holds counted (types that each hold the next twice double with every type), is a problem at its `Type:` line.

### Under `Machine:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Owned by:` | `Owned by: member, clerk` | `ownedBy`, a string for one actor and a list for several |
| `Read by:` | `Read by: staff, support` | `readBy`, the actors whose people read every owner's instances (get, the push, views), each read recorded. Each names roles, is no owner and holds no owner's role. A move stays the owner's, except by a trigger's `Moved by:` |
| `System` | alone | `system: "<id>/main"` |
| `System at:` | `System at: flight/tx101` | `system: "flight/tx101"` |
| `System keyed by:` | `System keyed by: shopId, tillId` | `system: { "keyedBy": [...] }` |
| `Started by:` | `Started by: "has an order"` | `start` |
| `Begins in:` | `Begins in: Draft` | `initial`; without it, the first state |
| `Version:` | `Version: 2` | `version` |
| `Migrates from:` | `Migrates from: 1 with Shop.Migrations.CheckoutFromVersion1` | `migrations."1"` |
| `Differential` | alone | `differential: true` |
| `Starts with:` | `Starts with: items is [], receipt is nothing` | `initialContext`, each value typed by its field |
| `Context:` | a field (see *Fields*), or `Context: target may be empty` | `context` (see *Context*) |
| `State:` | `State: Paid "is paid"`, or `State: Paid "is paid" committed` | `states.Paid` |
| `State:` | `State: Arrived "has arrived" ends`, or `State: Lost "is lost" fails` | `states.Arrived` with `ends: "done"`, `states.Lost` with `ends: "failed"`: where a spawned machine ends, giving its parent the done or failed outcome. A state it ends in runs no train and spawns nothing |
| `Trigger:` | `Trigger: Fire "fires at {square} in {subject}"` | `triggers.Fire` |
| `Guard:` | `Guard: hasLoaves when loaves is more than 0` | `guards.hasLoaves.rule` |
| `Runs:` | `Runs: FireShot in Firing`, or `Runs: Bakery.Trains.ITakePayment in Paying` | `invokes.Firing`, train `<Trains in>.IFireShotTrain` or the dotted name as written |
| `Spawns:` | `Spawns: parcel in Shipping` | `invokes.Shipping` with `spawns: "parcel"`: entering Shipping starts a parcel in its initial state, owned by the order's owner, and writes its id into `parcelId`, a context field of Shipping that is a uuid and may be empty. Its only lines are `Outcome:` lines, `when it is done`, `when it fails` and `when it is called off`. The parcel is another machine of the lexicon, owned the way the order is, with a state it ends in, and read by no actor the order is not read by |
| `Decides:` | `Decides: ticket-route in Triaging` | `invokes.Triaging.decides`; a state runs a train or makes a decision, not both |
| `Link:` | `Link: "the receipt for {subject}" to order by orderId` | `links` |
| `Rule:` | `Rule: checkout:priced with Shop.Rules.TotalIsPriced, example true` | `rules` |
| `Reduction:` | `Reduction: checkout:add-item with Shop.Rules.AddItem, example items is ["bread"]` | `reductions` |
| `Lookup:` | `Lookup: deliveredAt with Shop.Lookups.DeliveredAt, example "2026-11-20T12:00:00Z"` | `lookups`; the example is what an in-memory run reads in its place |
| `Lookup:` | `Lookup: orderedAt from orderId, example "2026-11-20T12:00:00Z"` | `lookups`, with `from`: the context fields the delegate the host registers under the name is given, in order; each must be a context field of the machine |

A machine has `Owned by:` or one of the three `System` lines, and is refused with both or neither.

### Under `State:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Requires:` | `Requires: receipt is not empty` (a rule, see *Rules*) | `requires` |
| `Context:` | a field, one per line; no `may be empty` form | the state's own `context`, in place of the machine's |

### Under `Trigger:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Input:` | a field, one per line: `Input: square is a Square` | `input` |
| `Sets:` | `Sets: target to square, loaves, shots to EmptyBoard` | `reduce: set`; a bare field is set from the input of its name |
| `Keeps` | alone | `reduce: keep` |
| `Clears` | alone | `reduce: clear` |
| `Resets` | alone | `reduce: reset` |
| `Reduces with:` | `Reduces with: checkout:add-item` | `reduce: custom` |
| `Guarded by:` | `Guarded by: hasLoaves`, or `Guarded by: hasLoaves, underTenLoaves` | `guard`, the first named; each after it is one of `checks`, in order |
| `Also guarded by:` | `Also guarded by: underTenLoaves`, one per line | `checks`, after those `Guarded by:` names |
| `Moved by:` | `Moved by: staff`, under a `Trigger:` | `movedBy`, the actors whose people fire the trigger on every owner's instances, each move recorded. Each is also under `Read by:`; not on an effect's trigger |
| `Effect:` | `Effect: Shop.Effects.ICharge, key prefix "checkout:charge", example "rcpt-1"`; the key prefix may be left out | `effect` |

A trigger reduces once: one of `Sets:`, `Keeps`, `Clears`, `Resets` and `Reduces with:`.

A trigger with more than one guard needs every guard it names to hold, tried in the order written: `Guarded by: a, b`
is the same as `Guarded by: a` with `Also guarded by: b`. Each needs a scenario refused because it is the first of them
to fail, with what the person is told: that message is the one the refusal carries when it fails, so the order decides
which message comes first.

### Under `Guard:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Holds:` | `Holds: "has something in it"` | `holds` |
| `Fails:` | `Fails: "has nothing in it"` | `fails` |

A guard that reads only the trigger's input may leave both out.

### Under `Runs:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Takes:` | `Takes: fleet, shots, owner` | `input`, each from the context field of its name; `owner` from `$owner` |
| `Input:` | `Input: square from target`, or `Input: memberId from the owner` | `input.square: "target"`, `input.memberId: "$owner"` |
| `Returns:` | `Returns: result is a string, shots is a string` | `output`, sorted by name |
| `Stores:` | `Stores: shots, result as yourShot` | a set step on every done outcome: `yourShot` from the output `result` |
| `Sets:` | `Sets: shots to EmptyBoard` | a set step on every done outcome, from an output field, a constant or a value |
| `Example:` | `Example: fleet is "f-1", board is EmptyBoard` | each done outcome's `examples` entry, where its `when` does not give the value |
| `Outcome:` | `Outcome: "the shot misses" when result is "miss"`, `… when it is done`, `… when it fails`, `… when it is called off` | `outcomes`, `done` with its `when`, `done`, `failed`, `cancelled` |

### Under `Decision:`

A decision is a question a decider answers about one context field, with every answer it may give declared. The
decider is a model or a rule table registered on the host; the lexicon never says where it runs.

| Keyword | Form | Glossary |
| --- | --- | --- |
| `About:` | `About: message`, required | `about`: the one context field the decider is given and judges |
| `Option:` | `Option: Refund "The customer wants their money back." at 0.7 costly`; `at` and `costly` may be left out | `options`, in the order written |
| `Level:` | `Level: Low "It can wait a week."`, lowest first | `options` of a score |
| `At least:` | `At least: 0.5` | `atLeast`: the confidence below which no answer is taken |
| `Refuses to guess` | alone | `refusesToGuess: true`: an answer below the bars fails, and there is no `unsure` outcome |
| `Eval:` | `Eval: at least 0.9` | `eval.atLeast`: the floor the decision's recorded accuracy is held to |
| `Decided by:` | `Decided by: support-model` | `decider`; `default` without it |

A choice has at least two `Option:` lines and a score at least two `Level:` lines, each with what it means in quotes:
the decider judges by the description, not by the name. A yes or no decision answers `Yes` or `No`, and its
`Option:` lines may only describe, bar or mark those two (`Option: Yes "A deadline today." at 0.8`). A bar is a
confidence from 0 to 1 in that answer. No line of a decision, or of a `Decides:` block, holds a URL.

### Under `Decides:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Outcome:` | `Outcome: "the ticket goes to refunds" when Refund and context orderTotal is at most 200`, `… when Refund`, `… when Low or Normal`, `… when unsure`, `… when it fails`, `… when it is called off` | `outcomes`: `done` with its `answers` and `when`, `unsure`, `failed`, `cancelled` |

Outcomes are tried in the order written, and the first that holds is taken. A rule after an answer reads the context
(`context` may be written or left out) and joins its parts with `and`. Every answer has an outcome, and so do a failure
and a cancellation, once each; so does an unsure answer, once, unless the decision refuses to guess. An answer marked
`costly` is taken only where the context agrees: the first outcome that takes it reads a context field other than the
`About:` one, or a custom rule, and a later outcome takes the same answer when that rule fails, with no rule of its own
or with the opposite one (`at most 200` and `more than 200`). A decision no machine makes is a problem at its line,
and so, when the machines are derived, is an outcome of a decision that no scenario shows: every answer is routed, so
each outcome needs a scenario whose When names it and whose Then says where it goes.

The state runs the library train `Trax.StateMachine.Persistence.Decisions.IDecideTrain`, given only the `About:` field,
which answers `choice` (the answer taken, or nothing when unsure) and `confidence`. The glossary reader fills that in;
derivation writes the decision, with its name, onto the state's invoke in the host file, and the IR sees an invoking
state whose outcomes name an answer only where their rules do, so rewording a question or a description, or moving a
bar, leaves the IR's hash alone.

### Under `View:` and `Field:`

| Keyword | Form | Glossary |
| --- | --- | --- |
| `Reads:` | `Reads: order, shop` | `reads`; a system machine at a fixed key is read at it |
| `Field:` | `Field: status from game's state`, `Field: shot from game's yourShot` | `fields.status.from: "game.state"` |
| `Label:` (under `Field:`) | `Label: Dealing "Dealing the fleets"` | `labels.Dealing` |

## Fields

`<name> is a <type>`, then clauses after commas:

| Clause | Glossary |
| --- | --- |
| `may be empty` | `nullable: true`; without it a field is never null |
| `at least 1`, `at most 12` | `minimum`, `maximum` |
| `one of "S", "M", "L"` | `enum` |
| `where <rule>`, last | `constraints` |

Types: `a string`, `a number`, `an integer`, `a boolean`, `an object`, `a list`; the string formats `a uuid`,
`a date`, `a time`, `a date-time`, `a date-time-offset`, `a duration`, `a uri`, `a char`; a named `Type:`
(`a Square`, `an Address`); `a list of <type>` (`a list of strings`, `a list of Squares`); and
`a map of <type> to <type>` (`a map of string to integer`). A map whose keys are any string writes no `keys` shape, as
the host writes a `Dictionary<string, T>`. Nothing nests inside a line: a record in a list is a named
type.

`Returns:` holds several fields on one line, separated by commas; a comma followed by a clause goes on with the field
before it.

## Rules

A rule is one comparison, or several joined by `and` or by `or`. A line that mixes the two is a problem: a rule that
needs both is a custom rule, written in C#, named in the lexicon (`checkout:priced holds`) and bound by a `Rule:`
line.

| Comparison | IR rule |
| --- | --- |
| `receipt is present`, `receipt is absent` | `present`, `absent` |
| `lookup orderedAt is absent or was less than 30 days ago` | `any` of `absent` and the comparison after `or`, on the same field |
| `receipt is not empty` | `nonEmpty` |
| `receipt is a string` | `ofType` (string, number, integer, boolean, list, object) |
| `tags is a list of strings` | `arrayOf` |
| `size is one of "S", "M"` | `oneOf` |
| `result is "hit"` | `oneOf` with the one value: the IR has no string equality |
| `approved is true` | `boolEquals` |
| `loaves is 3`, `is at least 3`, `is at most 3`, `is more than 3`, `is less than 3` | `compare`, `eq` `gte` `lte` `gt` `lt` |
| `tags has 3 items`, `has at least 3 items`, `has fewer than 3 items`, … | `count` |
| `code is 3 characters long`, `is at least 3 characters long`, … | `length` |
| `checkout:priced holds` | `custom` |
| `openedAt was less than 2 hours ago`, `was at most 30 days ago`, `was more than …`, `was at least …` | `age`, `lt` `lte` `gt` `gte`, the time as `P30D` or `PT2H` |

An age is the time from the date a field holds (a string with a zone, `2026-11-20T12:00:00Z`) to the time of the move,
in days, hours, minutes or seconds: a month or a year has no fixed length, and an age is never exactly equal. The
server reads the time from its clock and a client from the device's; a scenario's clock starts at
`2026-01-01T00:00:00Z` and moves with `When … pass`. `lookup deliveredAt` reads a value the server looks up for the move
(a `Lookup:` line binds its class, or names the fields its delegate is given) rather than a field: the delivery of the
order a return names, which the return does not hold. A delegate lookup runs for the instance's owner, never the
caller; a field it is given that is null or does not parse fails the guard, `is absent or` included. A `Requires:` line reads neither, since a state's requirement holds at any time, and an outcome's `when`
reads no lookup.

A field is read from the context in `Requires:`, `Guard:` and `where`, and from what the train returns in an
outcome's `when`. `input item` and `context item` say which, where it is not the default (a guard on the trigger's
input reads `input item is not empty`). A field an outcome's `when` reads from the context is one of the invoking
state's context fields, or a problem at its line.

## Values

Typed by the field they are for. A string is quoted, a number and an integer bare (an integer whole), a boolean `true`
or `false`, a list in brackets (`["bread", "rye"]`), and `nothing` is null, allowed only where the field may be empty.
A bare name is a constant, or, in `Sets:` and `Stores:`, a field of what the line reads from. A value of the wrong
type is a problem at its line. A value of a field with a list of values is written as declared: `"m"` for a field of
`"S", "M", "L"` is a problem, since rules compare values as written. A list nests at most 32 deep. A constant's value
may be another constant's name, and one that comes back round to itself is a problem at its line. An object field
takes no value in a lexicon; set it with a custom reduction.

## What is inferred

- **A machine's noun** (or a system machine's name) is its id with hyphens as spaces, unless quoted after the id. A
  system machine at a fixed key is at `<id>/main` unless `System at:` says otherwise.
- **Context.** Each field a `Context:` line declares, in the order written, then each field something writes and no
  line declares, sorted by name, with the type of what writes it: a trigger's input, a train's output, a constant or a
  value. A written field is never null unless a `Context: <field> may be empty` line says so. A field nothing writes
  is declared with its type. Two writes that disagree on the type are a problem at the second.
- **A train's full name.** A dotted name is taken as written; a plain one is `I<Name>Train` in the namespace of
  `Trains in:`, which is then required.
- **A train's input.** Each `Takes:` field from the context field of its name, `owner` from the instance owner, and
  each `Input:` line as written, in the order written. Given the train assemblies, every input the record has and no
  line writes is wired by the same rule, and `Takes:` is optional.
- **A train's output.** From `Returns:`, sorted by name. Given the train assemblies, `Returns:` is optional: without
  it the output is the record's, as the host reads it; with it, each field must have the record's type, format,
  nullability and values (a problem at the `Returns:` line otherwise), and the `Returns:` line is what is written, so
  the glossary is the same with the assemblies and without. A train whose types do not load is a problem at its
  `Runs:` line. An `Input:` line naming a field the input record does not have is a problem at its line.
- **Each done outcome** stores what `Stores:` and `Sets:` say, and its example is the value its `when` pins for each
  output field, then the `Example:` line's. An output field with neither is a problem at the outcome.
- **A view's reads** of a system machine at a fixed key carry the key.

The generated `glossary.json` is committed, so a reader can see what was filled in.

## The canonical glossary

The elaborated glossary is written in one form, so it can be compared byte for byte: each object's keys in the order
the schemas list them, every map in the order it was declared, two spaces of indent, a trailing newline, and nothing
escaped that JSON does not require (an apostrophe and non-ASCII text are written as they are).
