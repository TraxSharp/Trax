# ShopfrontPlain

The shop the Trax book builds (`../Shopfront`), written by hand in plain ASP.NET Core with the same
behaviour, so the two can be counted line by line. No Trax packages: minimal APIs, EF Core on
Npgsql, SQL migrations, a hosted service in a worker process.

- `ShopfrontPlain.Core`: the data model, the `ShopDbContext`, the SQL in `Data/Migrations` and
  the code the hub and the worker share, one folder per feature.
- `ShopfrontPlain.Hub`: the API. REST with JSON, bearer tokens with the roles `Customer` and
  `Staff`, and in Development the same dev token endpoint as Shopfront (`/dev/token/{user}`).
  A refusal is a `{ code, message }` body with the code and message the Trax side gives. It
  answers only the requests `Hosting/PersistedOperations.cs` lists (the storefront's and the
  staff's), outside Development always. It also runs the schedules (`Scheduling/`), and fails
  runs whose worker died.
- `ShopfrontPlain.Worker`: a separate process that runs the jobs the hub queues in Postgres: a
  checkout's order, an order's fulfilment, a return's check and its refund, the stock report,
  the low-stock check and the restock, and the timers of carts and parcels. In Development
  `/dev/supplier/{up|down}` flips its fake supplier.
- `web/`: the storefront, React over `fetch`. `src/api/` is what Shopfront's `trax client`
  generates, written by hand: the request and answer types, the calls, the returns client, a copy
  of the checkout's rules (which moves each state allows, the guards, where a move leads) so the
  page enables its buttons and shows a move before the hub answers, and the run's progress,
  read again every second until it ends.

Every order is a row in `shop."Runs"` with a row per step in `shop."RunSteps"`: what it was
given, where it failed, the failure's class and message. A run the worker is to take waits there
as `Queued`; placing an order queues its fulfilment that way, as a `FulfilOrder` run, one at a
time per order. Fulfilment stores the label it bought on the run, so staff can resume a failed
one from there (`POST /api/runs/{id}/resume`) or run it again from the top (`.../requeue`). A
failed scheduled run is retried with a doubling delay; past its retries it is a dead letter, staff
are told, and it waits for staff to requeue or acknowledge it (`/api/dead-letters`).

An accepted return queues its refund in `shop."Refunds"`, one row per return. The row keeps the
return reader's answers and the refund once each is had, so a retry after a failure reads them
back rather than asking again or refunding twice. A failed refund is tried twice more, with the
same doubling delay.

Staff decide the returns the check could not (`/api/staff/returns`). They list every customer's
returns, and each read of a customer's return is a row in `shop."StaffReads"`. Accepting one
moves it to Refunding and queues `shop."ReturnApprovalJobs"`, whose job schedules the refund as
an accepted check does and moves it to Accepted, or back to Unchecked when it cannot. Refusing
moves it to Declined. A customer keeps their own endpoints, and another's return reads as missing
there.

Deployed, the hub is run once with `--migrate` before any process of the new version starts;
each process serves `/health/live`, and the hub `/health/ready` (the database answers).

## Run it

From this folder, with Postgres on its default port:

```bash
docker run -d --name shopfront-plain-postgres -p 5432:5432 \
  -e POSTGRES_PASSWORD=shopfront -e POSTGRES_DB=shopfront_plain postgres:17
dotnet run --project ShopfrontPlain.Hub --urls http://localhost:5080 --environment Development
dotnet run --project ShopfrontPlain.Worker --urls http://localhost:5081 --environment Development
cd web && npm install && npm run dev
```

The hub allows the storefront's origin, `http://localhost:5173` (`Storefront:Origin`), and the
storefront finds the hub at `VITE_HUB_URL`, or `http://localhost:5080`.

## Tests

`trax-test book-sample-plain` builds the solution and runs `tests/ShopfrontPlain.Tests` against
the suite's Postgres. `returns.feature` and `staff.feature` are Shopfront's own files, linked from
`../Shopfront/features`, run through hand-written Reqnroll bindings against the hub and the
worker's job runners. The scenarios Shopfront runs in memory only run here too, with a fake order
check and a fake refund scheduling deciding the outcome. The same run then lints, tests (`web/src/checkout.test.ts`, the
checkout's rules in the page) and builds the storefront.

## Trax also does, not written here

- The operations console over runs, jobs and returns. Shopfront's `ConsoleTests` test it; the
  staff endpoints here are what it would call.
- The deploy tool (`trax.deploy.json`, `trax deploy`): this folder has only what a deployment
  needs of the app, the migrate step and the health endpoints.
- Live push to the browser: a return's or a checkout's changes, and a run's steps as they
  happen. The storefront reads a checkout again every second while it is Placing or Shipping,
  a run until it ends, and the returns lists, the customer's and the staff page's, every two
  seconds. A cart the timer abandons shows as Abandoned after the next move the
  hub refuses, not as it happens.
- Request ids on start, describe and send, so a retried request is not applied twice.
- A client-side copy of the return's rules. The checkout's is written by hand in
  `web/src/api/checkoutRules.ts` and kept in step with `CheckoutRules.cs` by hand: no exported
  definition or differential corpus checks that the two agree.
- Telling an open page that the hub's checkout rules changed since it was built
  (`CLIENT_OUTDATED`), so it reloads.
- React hooks for a return. The pages list returns and staff decide one with the calls in
  `web/src/api/returns.ts`; nothing on the page knows which moves a return allows.
- Recording every decision in a table of its own. Here the fraud answer, the candidate's answer
  and whether they agreed are the output of the run's `LooksFraudulent` step.
- Recovery of a return's check whose worker died after claiming it: that job stays claimed and
  the return stays Checking. Runs (orders, fulfilment, scheduled work) are failed by the hub.
- Refusing a resume after a deploy changed the workflow: Trax stores a hash of the chain with
  the checkpoint. Here a resume runs today's code on the stored label.
- A record of each parallel branch: the box and the courier's rates are one step here.
- Editing a schedule from the console, and the scheduler's own runs in the record.
- Telling the broadcaster's processes apart with a signing key: nothing is broadcast here.
- Calling off a running check by hand. A check here is called off only when its worker stops.
- Discarding a draft return or a checkout.
- Deriving the machine, its access list and its view from the feature and the lexicon: here the
  rules, the grants and the labels are written in C#.
