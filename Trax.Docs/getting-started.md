---
title: Quick start
description: "A tutorial that writes a returns process as scenarios and a lexicon, serves it from a .NET host, sends moves to it, and adds the train behind a move."
type: tutorial
area: general
section: none
nav_order: 1
snippet_context: none
---

# Quick start: write a return as scenarios

In this tutorial we write how a return works in plain English, serve it from an empty ASP.NET Core
project, and send it moves the way any client would: one the server accepts, and one it refuses
with the message the scenario gave. Then we add the train that does the work behind a move. It
takes one sitting, and each step shows what you should see.

The words this page uses:

- A **scenario** is one Given/When/Then example of what happens. A **feature file** (`.feature`)
  holds scenarios.
- A **lexicon** is the short glossary of what the scenarios' words mean: who acts, the states, the
  moves and the guards.
- A **machine** is what Trax derives from the two: a return is always in one state, and changes
  only by a move the server allows.
- A **guard** is a check on a move, with the message the caller gets when it fails.
- A **train** is the work behind a move: a chain of small steps, recorded as it runs.

The [Glossary](/docs/reference/glossary) has the rest. The shop in [the book](/docs/book) is this
same return, grown into a whole application.

## Requirements

- The .NET 10 SDK. Trax packages target `net10.0` only.
- `curl`, to send the moves.

Nothing else. Runs and returns are recorded in a SQLite file here; a deployed app records them in
Postgres. RabbitMQ is only for work spread over several processes, and GraphQL only serves what you
expose. Trax goes into an ASP.NET Core app you already have, a layer at a time: a single workflow
needs only `Trax.Core` ([Trax.Core on its own](/docs/core)). [Packages](/docs/reference/packages)
lists every package and what it needs.

Every Trax package releases at one version, and a minor release can change public API. [Versioning
and stability](/docs/reference/versioning) says what each release may change.

## 1. Create the project

The scenarios and what Trax derives from them sit beside the project, so start with a folder for
both, and install the `trax` tool into it:

```bash
mkdir returns && cd returns
dotnet new tool-manifest
dotnet tool install Trax.Cli
dotnet new web -n Returns
```

Replace `Returns/Returns.csproj` with this:

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Trax.Effect.Data.Sqlite" Version="1.69.0" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Progress" Version="1.69.0" />
    <PackageReference Include="Trax.Mediator" Version="1.69.0" />
    <PackageReference Include="Trax.Scheduler" Version="1.69.0" />
    <PackageReference Include="Trax.Api.GraphQL" Version="1.69.0" />
    <PackageReference Include="Trax.Api.GraphQL.PersistedOperations" Version="1.69.0" />
    <PackageReference Include="Trax.Api.Auth.Jwt" Version="1.69.0" />
  </ItemGroup>

  <ItemGroup>
    <!-- What trax machine from-gherkin derives, copied beside the app, which serves it. -->
    <None Include="../machines/*" LinkBase="machines" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

Every Trax package shares one version, the release this site was published from. Install the
`trax` tool at the same version. If your project also pins EF Core, Npgsql or a
`Microsoft.Extensions.*` package itself and the restore fails with `NU1605`, see
[Packages](/docs/reference/packages).

## 2. Write the scenarios

A customer starts a return, says why they are sending the order back, and sends it to be checked. A
return with no reason is refused.

`features/returns.feature`:

```gherkin file=features/returns.feature
Feature: Returning an order
  A customer sends an order back and says why.

  Background:
    Given Ada is a customer
    And Ada has a return

  Scenario: A return says which order and why
    When Ada fills in her return for order "A-1001" because "It arrived broken"
    Then Ada's return is a draft

  Scenario: A return with a reason is sent to be checked
    Given Ada's return has a reason
    When Ada sends her return
    Then Ada's return is being checked

  Scenario: A return with no reason is refused
    Given Ada's return has no reason
    When Ada sends her return
    Then Ada is told "Say why you are sending it back."
    And Ada's return is still a draft
```

The lexicon says what those words mean. It sits beside the feature, one fact per line, each line
starting with a keyword.

`features/returns.lexicon`:

```text file=features/returns.lexicon
Version: 1

Actor: customer "a customer"
  Roles: Customer

Machine: order-return "return"
  Owned by: customer
  Started by: "has a return"

  State: Draft     "is a draft"
  State: Checking  "is being checked"

  Trigger: Describe "fills in {subject} for order {orderId} because {reason}"
    Input: orderId is a string
    Input: reason is a string
    Sets: orderId, reason
  Trigger: Send "sends {subject}"

  Guard: hasReason when reason is not empty
    Holds: "has a reason"
    Fails: "has no reason"
```

- **`Actor:`** A customer is anyone whose sign-in carries the `Customer` role. `Ada is a customer`
  is how a step says it.
- **`Machine:`** The machine's id is `order-return`, and `Ada's return` names one. A return belongs
  to the customer who starts it, and `Ada has a return` starts one.
- **`State:`** Each state with the words a step uses for it. The first is where a return starts.
- **`Trigger:`** Each move with its phrase. `{orderId}` and `{reason}` are inputs, quoted in a step,
  and `Sets:` keeps both on the return.
- **`Guard:`** `hasReason` holds when the reason is not empty. Its phrases set a return up either
  way in a Given, and the scenario that is refused gives its message.

Every keyword is in the [lexicon reference](/docs/reference/lexicon).

## 3. Derive the machine

From the `returns` folder:

```bash
dotnet trax machine from-gherkin --features features --out machines
```

It writes `machines/`: `order-return.ir.json`, the machine; `host.json`, what only the server reads,
such as who may make each move; `access.txt`, one line per grant, for a reviewer; and
`glossary.json`, the lexicon spelled out. It replays every scenario on what it derived, and refuses
features that contradict each other, naming the file and line. `access.txt` reads:

```text file=machines/access.txt
@customer: roles Customer
order-return Describe: customer
order-return Send: customer
order-return read: customer
order-return start: customer
```

Nobody else may start a return, read one or move one: a move no scenario shows anyone making is not
served at all. Then run the scenarios on the machine, in memory:

```bash
dotnet trax machine run --features features --machines machines
```

All three pass. Derive again after every change to the scenarios or the lexicon; in CI,
`dotnet trax machine from-gherkin --features features --out machines --check` fails when the
committed `machines/` no longer matches them.

## 4. Serve it

`Returns/Program.cs`:

```csharp compile=served
using Trax.StateMachine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UseSqlite("Data Source=returns.db"))
        .AddStateMachines(machines => machines.ServeFeatures("machines", typeof(Program).Assembly))
        .AddMediator(typeof(Program).Assembly)
);

// In Development, the host signs its own tokens, from POST /dev/token.
builder.Services.AddTraxJwtAuth(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization();

// Machines are served as persisted operations. Shadow mode also runs queries sent inline, as
// curl sends them, and logs each one.
builder.Services.AddTraxGraphQL(graphql =>
    graphql.UsePersistedOperations(persisted =>
        persisted.SingleNode().RequirePersisted(false).LogNonPersistedRequests(true)
    )
);

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.MapTraxDevTokens();

app.Run();
```

- **`UseSqlite`** creates `returns.db` and the `trax` tables in it when the app starts.
- **`ServeFeatures("machines", ...)`** serves what step 3 derived, with the access `host.json`
  gives. The assembly after it is where the trains the machine runs are found, from step 6.
- **`AddTraxJwtAuth`** and **`MapTraxDevTokens`** give each person a token in Development, so Ada
  can sign in with a name and a role. Outside Development there is no `/dev/token`, and the host
  needs a real sign-in ([AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth)).
- **`AddTraxGraphQL`** serves the machine as `machines { orderReturn { ... } }`, one mutation per
  move.

The Trax packages add the `using` lines for their setup methods (`AddTrax`, `UseSqlite`,
`AddTraxGraphQL` and the rest), so the file needs only the one for `AddStateMachines`.
[Packages](/docs/reference/packages#namespaces-a-package-imports-for-you) lists them, and
`<TraxImplicitUsings>false</TraxImplicitUsings>` turns them off.

Start it on port 5080, which every step on this page uses:

```bash
dotnet run --project Returns --urls http://localhost:5080
```

The log ends with `Now listening on: http://localhost:5080` and `Hosting environment: Development`.

## 5. Send it moves

In a second terminal, sign in as Ada and start a return:

```bash
ADA=$(curl -s http://localhost:5080/dev/token -H 'Content-Type: application/json' \
  -d '{"name":"ada","roles":["Customer"]}' | cut -d'"' -f4)
G=http://localhost:5080/trax/graphql
curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' \
  -d '{"query":"mutation { machines { orderReturn { start(requestId: \"r-1\") { id state } } } }"}'
```

```json
{"data":{"machines":{"orderReturn":{"start":{"id":"0f6c1a9e-6a52-4a1f-8d0e-2c43b8f1e7a1","state":"Draft"}}}}}
```

The server mints the id. Keep it, and send the return before saying why:

```bash
ID=<the return's id>
send() { curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' -d '{
  "query": "mutation($id: UUID!) { machines { orderReturn { '"$1"' { state problem { code message } } } } }",
  "variables": { "id": "'$ID'" } }'; echo; }
send 'send(id: $id, requestId: \"r-2\")'
```

```json
{"data":{"machines":{"orderReturn":{"send":{"state":null,"problem":{"code":"GUARD_FAILED","message":"Say why you are sending it back."}}}}}}
```

The message is the one the scenario wrote, and nothing changed: the return is still a draft. Fill it
in and send it again:

```bash
send 'describe(id: $id, input: { orderId: \"A-1001\", reason: \"It arrived broken\" }, requestId: \"r-3\")'
send 'send(id: $id, requestId: \"r-4\")'
```

```json
{"data":{"machines":{"orderReturn":{"describe":{"state":"Draft","problem":null}}}}}
{"data":{"machines":{"orderReturn":{"send":{"state":"Checking","problem":null}}}}}
```

The server checked each move against the stored state, the caller and the guard. Sign in as someone
else and send Ada's return, and the answer is `NOT_FOUND`: another customer's return reads as one
that does not exist. A caller with no token is refused before anything runs. Stop the app with
Ctrl+C before the next step.

## 6. Add the train that checks the return

A sent return waits in Checking, and nothing checks it yet. That is work, and work is a train. The
shop accepts the return of an order it knows and refuses any other.

Add the outcomes to the lexicon. The `Runs:` line says Checking runs the train, what it takes from
the return, what it answers, and a phrase for each way it can end. Add the three states under
`State: Checking`, and the `Runs:` block at the end of the machine:

`features/returns.lexicon`:

```text file=features/returns.lexicon
Version: 1

Actor: customer "a customer"
  Roles: Customer

Machine: order-return "return"
  Owned by: customer
  Started by: "has a return"

  State: Draft     "is a draft"
  State: Checking  "is being checked"
  State: Accepted  "is accepted"
  State: Refused   "was refused"
  State: Unchecked "could not be checked"

  Trigger: Describe "fills in {subject} for order {orderId} because {reason}"
    Input: orderId is a string
    Input: reason is a string
    Sets: orderId, reason
  Trigger: Send "sends {subject}"

  Guard: hasReason when reason is not empty
    Holds: "has a reason"
    Fails: "has no reason"

  Runs: Returns.IReturnOrderTrain in Checking
    Takes: orderId
    Returns: accepted is a boolean
    Outcome: "the return is accepted"       when accepted is true
    Outcome: "the return is refused"        when accepted is false
    Outcome: "the return cannot be checked" when it fails
    Outcome: "the return is called off"     when it is called off
```

Every state that runs a train needs a scenario for each way the run can end: done, failed and
called off. Add four to the end of the feature:

`features/returns.feature`:

```gherkin file=features/returns.feature
Feature: Returning an order
  A customer sends an order back and says why. The shop checks the order before it takes the return.

  Background:
    Given Ada is a customer
    And Ada has a return

  Scenario: A return says which order and why
    When Ada fills in her return for order "A-1001" because "It arrived broken"
    Then Ada's return is a draft

  Scenario: A return with a reason is sent to be checked
    Given Ada's return has a reason
    When Ada sends her return
    Then Ada's return is being checked

  Scenario: A return with no reason is refused
    Given Ada's return has no reason
    When Ada sends her return
    Then Ada is told "Say why you are sending it back."
    And Ada's return is still a draft

  Scenario: The shop accepts the return of an order it knows
    Given Ada's return has a reason
    When Ada sends her return
    Then Ada's return is being checked
    When the return is accepted
    Then Ada's return is accepted

  Scenario: The shop refuses the return of an order it does not know
    Given Ada's return has a reason
    When Ada sends her return
    Then Ada's return is being checked
    When the return is refused
    Then Ada's return was refused

  Scenario: A check that fails leaves the return unchecked
    Given Ada's return has a reason
    When Ada sends her return
    Then Ada's return is being checked
    When the return cannot be checked
    Then Ada's return could not be checked

  Scenario: A check called off leaves the return unchecked
    Given Ada's return has a reason
    When Ada sends her return
    Then Ada's return is being checked
    When the return is called off
    Then Ada's return could not be checked
```

In memory, `When the return is accepted` stands in for the train's answer, so the scenarios run
without it. Derive again and run them:

```bash
dotnet trax machine from-gherkin --features features --out machines
dotnet trax machine run --features features --machines machines
```

All seven pass. Now the train. Its input and output are records whose properties are the lexicon's
names in PascalCase: `Takes: orderId` is `OrderId`, and `accepted` is `Accepted`.

`Returns/ReturnOrderTrain.cs`:

```csharp compile=train
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Returns;

public record ReturnOrderInput
{
    public required string OrderId { get; init; }
}

public record ReturnOrderOutput(bool Accepted);

// Run by a return's Checking state, for the customer who sent it.
[TraxAuthorize(Roles = "Customer")]
public partial class ReturnOrderTrain : ServiceTrain<ReturnOrderInput, ReturnOrderOutput>
{
    protected override Task<Either<Exception, ReturnOrderOutput>> Junctions() =>
        Chain(
                "CheckTheOrder",
                (ReturnOrderInput input) => new ReturnOrderOutput(Shop.Orders.Contains(input.OrderId))
            )
            .Resolve();
}

// A real shop looks the order up in its own tables, as the book's does.
public static class Shop
{
    public static readonly string[] Orders = ["A-1001", "A-1002"];
}
```

- **`partial`** is all it takes for Trax's source generator to write `IReturnOrderTrain` beside the
  class. Its full name, `Returns.IReturnOrderTrain`, is the one the `Runs:` line gives, and the one
  Trax records each run under.
- **`Chain("CheckTheOrder", ...)`** is a step written inline, recorded under its name like any
  other. A step that needs more than a line is a class of its own
  ([Trains and junctions](/docs/core/trains-and-junctions)).
- **`[TraxAuthorize]`** says who the train runs for. The host checks at startup that every move into
  Checking requires at least as much, and `Send` is the customer's.

A state that runs a train only queues the run, so the host needs something to run it. In
`Returns/Program.cs`, change `AddTrax` to:

```csharp compile=train
using Trax.StateMachine.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UseSqlite("Data Source=returns.db").AddJunctionProgress())
        .AddStateMachines(machines => machines.ServeFeatures("machines", typeof(Program).Assembly))
        .AddMediator(typeof(Program).Assembly)
        .AddScheduler()
);

// In Development, the host signs its own tokens, from POST /dev/token.
builder.Services.AddTraxJwtAuth(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization();

// Machines are served as persisted operations. Shadow mode also runs queries sent inline, as
// curl sends them, and logs each one.
builder.Services.AddTraxGraphQL(graphql =>
    graphql.UsePersistedOperations(persisted =>
        persisted.SingleNode().RequirePersisted(false).LogNonPersistedRequests(true)
    )
);

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.MapTraxDevTokens();

app.Run();
```

`AddScheduler()` runs the queued train on this host's own workers. `AddJunctionProgress()` lets a
run stop between steps when the return leaves Checking before it finishes.

## 7. Watch the train move the return

Start the app again with the same `dotnet run` command. Back in the second terminal, sign Ada in
again (a token lasts only as long as the run of the app that signed it), start a new return, fill
it in for order `A-1001`, and send it:

```bash
ADA=$(curl -s http://localhost:5080/dev/token -H 'Content-Type: application/json' \
  -d '{"name":"ada","roles":["Customer"]}' | cut -d'"' -f4)
curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' \
  -d '{"query":"mutation { machines { orderReturn { start(requestId: \"r-5\") { id state } } } }"}'
ID=<the new return's id>
send 'describe(id: $id, input: { orderId: \"A-1001\", reason: \"It arrived broken\" }, requestId: \"r-6\")'
send 'send(id: $id, requestId: \"r-7\")'
```

Each request id is new: a request the server has seen before answers as it did the first time,
so `r-1` would hand back the first return. The send answers `Checking`, as before, and the
scheduler picks up the train's run. A moment later, ask for the return:

```bash
curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' -d '{
  "query": "query($id: UUID!) { machines { orderReturn { get(id: $id) { state } } } }",
  "variables": { "id": "'$ID'" } }'
```

```json
{"data":{"machines":{"orderReturn":{"get":{"state":"Accepted"}}}}}
```

The train answered `accepted: true`, and the lexicon's outcome moved the return to Accepted. No
code of yours polled for the result or moved the return. A return for order `A-9999` ends
`Refused`. Every run of the train is a row in `returns.db`, with its input, its output and, for a
run that failed, the step and the exception.

We now have one process that serves a machine written as scenarios, checks every move against it,
and runs the train behind a move.

## Next steps

- [The Trax book](/docs/book) builds the whole shop from the ground up, starting from a single
  train: recording runs, the shop's own data, staff and sign-in, GraphQL, the operations console,
  schedules and retries, workers, checkout as a C# machine, and returns as scenarios in
  [chapter 14](/docs/book/returns-are-written-as-features). It is the long version of this page.
- [Write machines as features](/docs/statemachine/write-machines-as-features): every lexicon line,
  timers, policies between machines, views, and running the scenarios against the host.
- [Author a state machine](/docs/statemachine/authoring): the same rules as a C# class.
- Record runs in Postgres instead of SQLite: [UsePostgres](/docs/sdk-reference/configuration/use-postgres),
  as the book does from [chapter 3](/docs/book/every-order-is-recorded).
- Run a train on a schedule: [Set up the scheduler](/docs/scheduler/setup), or the book's
  [chapter 9](/docs/book/scheduled-work).
- Watch the runs in the [operations console](/docs/dashboard/add-the-console-to-a-host), or the
  book's [chapter 8](/docs/book/the-operations-console).
- Call a train over GraphQL with [TraxQuery and TraxMutation](/docs/sdk-reference/graphql-api/trax-graphql-attribute),
  and [secure the host](/docs/security/secure-a-graphql-host) before it runs outside Development.
- [Generate a client](/docs/book/a-generated-client) that knows which moves each state allows.

## SDK Reference

> [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines) | [Feature machines](/docs/sdk-reference/statemachine-api/feature-machines) | [Machines root](/docs/sdk-reference/graphql-api/machines) | [Result codes](/docs/sdk-reference/statemachine-api/result-codes) | [UseSqlite](/docs/sdk-reference/configuration/use-sqlite) | [AddMediator](/docs/sdk-reference/configuration/add-mediator) | [AddScheduler](/docs/sdk-reference/scheduler-api/add-scheduler) | [AddJunctionProgress](/docs/sdk-reference/configuration/add-junction-progress) | [AddTraxGraphQL / UseTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql) | [UsePersistedOperations](/docs/sdk-reference/persisted-operations/use-persisted-operations) | [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth) | [Chain](/docs/sdk-reference/train-methods/chain) | [ServiceTrain](/docs/sdk-reference/trains-and-junctions/service-train) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize)
