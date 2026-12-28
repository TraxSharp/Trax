<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset=".github/brand/lockup-on-dark.svg">
    <img src=".github/brand/lockup.svg" width="400" alt="Trax .NET">
  </picture>
</h1>

<p align="center">
  <b>One description of your app, for the whole team.</b><br>
  You write what your app does. Trax handles the parts that have to be right every time.
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="https://traxsharp.net/docs/introduction">Trax in five minutes</a> ·
  <a href="https://traxsharp.net/docs">Docs</a> ·
  <a href="https://traxsharp.net/docs/book">The book</a> ·
  <a href="Trax.Samples">Samples</a>
</p>

<p align="center">
  <a href="https://github.com/TraxSharp/Trax/actions/workflows/ci.yml"><img src="https://github.com/TraxSharp/Trax/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://www.nuget.org/packages?q=Trax"><img src="https://img.shields.io/nuget/v/Trax.Effect" alt="NuGet"></a>
  <a href="https://www.npmjs.com/package/@traxsharp/state-machine"><img src="https://img.shields.io/npm/v/@traxsharp/state-machine" alt="npm"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="License: MIT"></a>
</p>

<p align="center">
  <img src="Trax.Docs/images/propose-decide.svg" width="768" alt="Outside Trax, a browser, a script and an AI agent each send a move, never the new state. Inside Trax, the move arrives through the API, which knows who is calling, and Trax checks it against the stored state: is the move allowed from here, may this caller make it, and do the data and evidence hold up. You write the rules for the last two. All three pass and Trax saves the new state, then runs your own code, such as charging the card or emailing the buyer; any one fails and the client gets a code such as GUARD_FAILED with your reason, and nothing changes.">
</p>

Trax is a set of NuGet packages for ASP.NET Core with the safe defaults already chosen. You still
write the code that runs your app, the handlers that charge a card, send an email or call a model.
Trax decides how that code is reached. Nothing is served until a rule says who may call it, every
request is checked on the server against the state it stored before your code runs, and every run
is recorded in your own database.

It is meant for teams where not everyone is a developer. A product manager can write how the app
behaves as plain-English scenarios, alone or with an AI model, and Trax turns them into the rules
the server applies and the tests CI runs. Code written in a hurry, by a person or a model, starts
out closed instead of open.

<p align="center">
  <img src="Trax.Docs/images/one-sentence.svg" width="768" alt="One scenario from the returns feature: when Ada sends a return that has no reason, she is told 'Say why you are sending it back.' and her return is still a draft. Each of six people takes words from it and gets one thing back. Product: has no reason becomes the rule that a return goes from Not sent to Being checked only with a reason. Frontend: the message, under the Reason field. QA: the scenario's name, as a passing test. Security: sends becomes who may send a return, customers and the support agent. Operations: is still a draft is the return's status in the console, Not sent. AI agents: an agent that sends it gets the same message.">
</p>

## Quick start

```bash
dotnet new install Trax.Samples.Templates
dotnet new trax-hub -n MyApp      # or trax-api, trax-scheduler
cd MyApp && dotnet run            # http://localhost:5400/trax/graphql and /trax/dashboard
dotnet test tests/MyApp.Tests
```

`trax-hub` is a GraphQL API, a scheduler and the operations console in one process, storing runs
in memory so it needs no database. All Trax packages release at one version; install the same
version of each.

[Getting started](https://traxsharp.net/docs/getting-started) builds one from an empty folder.
[The book](https://traxsharp.net/docs/book) builds a shop, one feature per chapter.

## What you write, and what Trax does

| You write | Trax does |
|---|---|
| The work: small steps, each a plain C# class | Runs them in order, stops at the first failure, records the run |
| The states and the moves between them, in C# or as plain-English scenarios | Stores the state, and refuses any move you did not list |
| Who may make each move | Reads the caller from your app's sign-in, and refuses anyone else |
| The checks a move must pass, and the reason each gives | Runs them on the server, and sends your reason back when one fails |
| When background work runs, and how often to retry it | Queues it, retries it, and shows it in the operations console |

The book's shop is in the repository twice with the same behaviour and the same tests: once with
Trax, and once by hand in plain ASP.NET Core
([`Trax.Samples/book/ShopfrontPlain`](Trax.Samples/book/ShopfrontPlain)). CI builds and tests both.
Trax's side is 5022 lines and the hand-written side 9356, before counting what the plain side leaves
out. The figure is counted from the files on every redraw.

<p align="center">
  <img src="Trax.Docs/images/with-and-without.svg" width="768" alt="The book's shop, written twice and counted with wc -l, feature by feature, plain ASP.NET Core against Trax. Checkout: 545 against 249. Placing an order: 580 against 453. Returns: 992 against 352. Refunds: 324 against 295. Fulfilment: 341 against 240. Scheduled work: 811 against 243. Runs and failures: 649 against 54. Data, sign-in, hosts: 1192 against 463. Pages: 319 against 317. Calls from the page: 557 against 34. Tests: 3046 against 2322. In all, 9356 lines against 5022. Trax also writes 3428 lines for you, the TypeScript client, its schema, the tests' C# client and the migration, counted on neither side.">
</p>

## Example

A checkout, from [the book](https://traxsharp.net/docs/book). The rules are a state machine:

```csharp from=Trax.Samples/book/Shopfront/Shopfront.Core/Machines/Checkout/CheckoutMachine.cs
m.In(CheckoutState.Address)
// ...
    .On(CheckoutTrigger.ChoosePayment)
    .AnyAuthenticated()
    .WithInput<PaymentInput>()
    .When(Input((PaymentInput i) => i.PaymentToken).NonEmpty())
    .Because("Choose how to pay.")
// ...
    .To(CheckoutState.Payment);

m.In(CheckoutState.Payment)
// ...
    .On(CheckoutTrigger.PlaceOrder)
    .Requires(Roles.Customer)
    .To(CheckoutState.Placing);
// ...
m.In(CheckoutState.Placing)
    .Context<PlacingContext>()
    .Invokes<IPlaceOrderTrain>()
    .Takes((PlacingContext c) => c.Lines, c => c.PaymentToken)
    .OnDone(CheckoutState.Placed, reduce: SetFromInput((PlacedContext c) => c.OrderId))
    .OnFailed(CheckoutState.Failed)
    .OnCancelled(CheckoutState.Failed);

m.In(CheckoutState.Failed)
    .On(CheckoutTrigger.Retry)
    .Requires(Roles.Customer)
    .To(CheckoutState.Placing);
```

The work is yours. Trax calls it a train, and each step a junction, a class or a lambda; a step
that throws stops the rest, so no card is charged for an order that cannot be filled:

```csharp from=Trax.Samples/book/Shopfront/Shopfront.Core/Trains/PlaceOrder/PlaceOrderTrain.cs
public partial class PlaceOrderTrain : ServiceTrain<PlaceOrderInput, PlaceOrderOutput>
{
    protected override Task<Either<Exception, PlaceOrderOutput>> Junctions() =>
        // The customer the order is for: the caller, or the owner of the checkout that placed it.
        Chain(
                "IdentifyCustomerJunction",
                (PlaceOrderInput _, TraxCaller caller) =>
                    new Customer(
                        caller.UserKey ?? throw new TrainException("Sign in to place an order.")
                    )
            )
            .Chain<PriceCartJunction>()
            .Chain<AssessRiskJunction>()
// ...
            .Chain<ReserveStockJunction>()
            .Chain<TakePaymentJunction>()
            .Chain<ConfirmOrderJunction>()
            .Chain<QueueFulfilmentJunction>()
            .Resolve();
}
```

The class is `partial`: Trax writes its `IPlaceOrderTrain` interface, which the machine names.

Trax serves `ChoosePayment` and `PlaceOrder` as GraphQL mutations. Sending `PlaceOrder` from the
Address state gets `NO_TRANSITION`, a caller who is not a customer gets `FORBIDDEN`, and an empty
payment token gets `GUARD_FAILED` with "Choose how to pay.". The full machine is in
[`CheckoutMachine.cs`](Trax.Samples/book/Shopfront/Shopfront.Core/Machines/Checkout/CheckoutMachine.cs).

## Features

- State machines the server applies, with a TypeScript twin,
  [`@traxsharp/state-machine`](https://www.npmjs.com/package/@traxsharp/state-machine), so a page
  can show what is allowed before it asks.
- Machines, access rules and tests derived from plain-English
  [features](https://traxsharp.net/docs/statemachine/write-machines-as-features).
- Closed by default: an unguarded train stops the host at startup, and with persisted operations
  the server runs only the GraphQL documents you registered.
- A GraphQL API from your trains and machines, and a typed TypeScript client generated from it.
- A record of every run in Postgres or SQLite, with checkpoints a crashed run resumes from.
- Cron and interval schedules, retries and dead letters, with workers in other processes or in
  AWS Lambda.
- The operations console: every run, schedule, dead letter and machine, served by your host.
- `trax deploy`: one short file deploys the app to your own machine, AWS or Kubernetes, with each
  service limited to the domains it names. See [Deploy a Trax
  app](https://traxsharp.net/docs/reference/deploy-a-trax-app).

[What Trax does](https://traxsharp.net/docs/what-trax-does) lists every capability, with the book
chapter that teaches it and the package that ships it.

## Samples

- [**Shopfront**](Trax.Samples/book/Shopfront): the shop [the book](https://traxsharp.net/docs/book)
  builds, as it stands after the last chapter. Returns written as scenarios, checkout as a C#
  machine, trains behind the moves, a support agent under the staff's rules, a React storefront
  over the generated client, and the book's tests.
- [**ShopfrontPlain**](Trax.Samples/book/ShopfrontPlain): the same shop by hand in plain ASP.NET
  Core, with the same behaviour and tests, for the line counts above.

The other samples each show one part on its own:

<table>
  <tr>
    <td width="50%"><a href="Trax.Samples/samples/StateMachine"><img src="Trax.Samples/samples/StateMachine/screenshot.png" alt="The StateMachine sample: a checkout machine in the browser, the triggers a user can fire, and a panel listing what the server just did."></a></td>
    <td width="50%"><a href="Trax.Samples/samples/Recovery"><img src="Trax.Samples/samples/Recovery/screenshot.png" alt="The Recovery sample: a refund train's code, the model's recorded answers, and a timeline where the first attempt crashes and the second resumes from a checkpoint."></a></td>
  </tr>
  <tr>
    <td><a href="Trax.Samples/samples/StateMachine"><b>StateMachine</b></a>: a checkout the browser drives and the server decides, with a charge recorded once, however often it is sent.</td>
    <td><a href="Trax.Samples/samples/Recovery"><b>Recovery</b></a>: a crashed run resumes without asking its model the same questions twice.</td>
  </tr>
</table>

- [**Board**](Trax.Samples/samples/Board): AI agents work bug tickets under the same rules as a
  person, and a ticket moves only when a check the server runs passes.
- [**ChatService**](Trax.Samples/samples/ChatService): a chat server whose messages are trains,
  pushed to rooms over GraphQL subscriptions.
- [**Scheduling**](Trax.Samples/samples/Scheduling): cron and interval schedules, retries, and a
  dead letter to requeue.
- [**DistributedWorkers**](Trax.Samples/samples/DistributedWorkers): one process schedules, others
  run the work, sharing only Postgres and RabbitMQ.

Every sample is in [Trax.Samples](Trax.Samples), with how to run it.

## Where this fits

One folder per layer, all released at one version from this repository. Each .NET folder depends only on the folders
above it, so you can take as few layers as you need.

| Folder | What it adds |
|---|---|
| [Trax.Analyzers](Trax.Analyzers) | The Roslyn rules every Trax folder builds under, shipped as the opt-in `Trax.Analyzers` package |
| [Trax.Core](Trax.Core) | Trains, junctions and the chain, with no database and no DI container |
| [Trax.Effect](Trax.Effect) | A recorded run for every execution (Postgres, SQLite or in memory), DI, effect providers |
| [Trax.StateMachine](Trax.StateMachine) | State machines a page drives and the server applies, in C#, TypeScript and Rust, held to one conformance kit |
| [Trax.Mediator](Trax.Mediator) | The train bus: run a train by handing over its input, with every chain checked at startup |
| [Trax.Scheduler](Trax.Scheduler) | Cron and interval schedules, retries, dead letters, and workers on other machines or in Lambda |
| [Trax.Api](Trax.Api) | GraphQL generated from your trains and machines: a mutation per machine event, authorization checked on the server, persisted operations, audit, live subscriptions and the operations console your host serves |
| [Trax.Egress](Trax.Egress) | The egress image `trax deploy` puts beside a service to hold its outbound traffic to a list of names |
| [Trax.Cli](Trax.Cli) | The `trax` tool: scaffold a hub and trains from an OpenAPI or GraphQL schema, derive and generate machines, generate typed clients, format lexicons, and deploy to compose, AWS or Kubernetes |
| [Trax.Samples](Trax.Samples) | Complete sample apps, and the `trax-api`, `trax-scheduler` and `trax-hub` templates |
| [Trax.Docs](Trax.Docs) | The documentation published at [traxsharp.net/docs](https://traxsharp.net/docs), and the decision records |
| [Trax.Website](Trax.Website) | The source of [traxsharp.net](https://traxsharp.net) |

Trax used to be split into one repository per layer (`TraxSharp/Trax.Core` and the rest). Those are archived; their
history is here, under each folder.

<details>
<summary><b>The coloured squares in release notes and pull requests</b></summary>

Release notes, pull requests and the docs mark each change with the parts of Trax it touches. The parts are concepts,
not folders: `Trax.Effect` alone holds data, plumbing and trains. A change that crosses several shows
several squares, innermost first.

| | Part | What it covers |
|---|---|---|
| 🟨 | Data | The run-record tables, migrations and the Postgres, SQLite and in-memory providers |
| 🟫 | Plumbing | Effect and junction providers, broadcasters (RabbitMQ, SignalR), lifecycle hooks |
| 🟩 | Trains | Trains, junctions, chains, decisions, `Parallel` |
| 🟪 | Machines | State machines, in .NET and in `@traxsharp/state-machine` |
| 🟧 | Dispatch | The train bus, authorization, the scheduler (manifests, retries, dead letters), remote workers and Lambda |
| 🟦 | Surface | Trax.Api: GraphQL, auth, persisted operations, generated clients, the operations console |
| ⬛ | Tooling | The `trax` CLI, analyzers, architecture guards, CI, releases, the docs |
| 🟥 | Security | Not a part: a flag on any change to authentication, authorization or what is exposed |

A release note headed 🟧🟦🟥, for example, changes how work is dispatched and what the API serves, and it is worth
reading for its security impact before you upgrade.

</details>

## Sponsors

<a href="https://constituentvoice.com/"><img src="https://github.com/constituentvoice.png" width="64" alt="Constituent Voice"></a>

Trax is sponsored by [Constituent Voice](https://constituentvoice.com/). To support it too, see
[GitHub Sponsors](https://github.com/sponsors/TraxSharp).

## Contributing

Read [AGENTS.md](AGENTS.md) before changing anything, then the `AGENTS.md` in the folder you are working in. Report
vulnerabilities privately as described in [SECURITY.md](SECURITY.md).

## License

MIT. There is no commercial edition, and there will not be one.

Trax is an independent open-source project and is not affiliated with the Utah Transit Authority, Trax Retail, or any
other organization using the Trax name.
