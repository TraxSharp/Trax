---
title: "21.3 The staff page"
description: "Chapter 21 of the Trax book, section 3: a staff page on the returns view's push, with accept and refuse."
type: tutorial
area: general
parent: "21. Staff decide returns"
grand_parent: The Trax book
nav_order: 3
snippet_context: none
follows: book/staff-decide-returns/the-approval-train
---

# 21.3 The staff page

The hub serves the returns view twice: as a query, `views { returns }`, and as a push,
`subscription { returnsViewChanged }`. The push sends the view as it reads now, then again whenever
a write changes what it shows the person watching. Staff are pushed every customer's returns; Ada is
pushed her own, and a write to Cy's return sends her nothing.

Export the manifest again and generate the client, as in
[chapter 17](/docs/book/a-generated-client/generate-the-client):

```bash
dotnet run --project Shopfront.Hub -- --trax-export-client ../web/src/trax/manifest.json
cd web
dotnet trax client --manifest src/trax/manifest.json --out src/trax --documents 'src/graphql/*.graphql'
```

`views.g.ts` now has `watchReturnsView` beside `readReturnsView`, and the return's client has
`Accept` and `Refuse`.

The storefront signs in as Ada. With `?staff` in the address it signs in as Bo, a staff member,
and shows the staff page instead. A deployed shop takes both from the identity provider the hub
trusts; the Development token endpoint takes `staff=true`.

`web/src/connection.ts`:

```ts file=web/src/connection.ts
import { configureTrax } from "./trax/index.g";

// Where the hub is: from the build's environment, or the hub `dotnet run` starts.
const HUB = import.meta.env.VITE_HUB_URL ?? "http://localhost:5080";

// Signs in with a Development token from the hub, as a customer or as staff, and points the
// generated client at it. Every request carries the token; the socket, which cannot carry a header, sends it when it
// opens. A deployed storefront gets its token from the identity provider the hub trusts instead.
export async function signIn(user: string, staff = false): Promise<void> {
  const token = await (await fetch(`${HUB}/dev/token/${user}${staff ? "?staff=true" : ""}`)).text();
  configureTrax({
    url: `${HUB}/trax/graphql`,
    socketUrl: `${HUB.replace("http", "ws")}/trax/graphql`,
    headers: () => ({ Authorization: `Bearer ${token}` }),
    connectionParams: () => ({ authToken: token }),
    user,
  });
}
```

`web/src/main.tsx`:

```tsx file=web/src/main.tsx
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { signIn } from "./connection";
import { StaffReturns } from "./Returns";

// The storefront signs in as Ada; ?staff opens the staff page, signed in as Bo.
const staff = new URLSearchParams(location.search).has("staff");

signIn(staff ? "bo" : "ada", staff).then(() =>
  createRoot(document.getElementById("root")!).render(
    <StrictMode>{staff ? <StaffReturns /> : <App />}</StrictMode>,
  ),
);
```

The orders list already shows staff every order: the shop's data context filters orders by caller,
and a staff caller passes the filter ([chapter 6](/docs/book/customers-and-staff)). It takes a
heading now, so the staff page can say whose orders they are.

`web/src/MyOrders.tsx`:

```tsx file=web/src/MyOrders.tsx
import { useEffect, useState } from "react";
import { myOrders, type MyOrdersResult } from "./trax/index.g";

type Order = NonNullable<NonNullable<NonNullable<MyOrdersResult>["nodes"]>[number]>;

// The orders the signed-in person may read: a customer's own, or every order for staff.
export function MyOrders({ title = "Your orders" }: { title?: string }) {
  const [orders, setOrders] = useState<Order[]>([]);

  useEffect(() => {
    myOrders().then((page) => setOrders(page?.nodes?.filter((o) => o !== null) ?? []));
  }, []);

  return (
    <section>
      <h2>{title}</h2>
      <ul>
        {orders.map((o) => (
          <li key={o.id}>
            {new Date(o.placedAt).toLocaleString()}: {o.total}
          </li>
        ))}
      </ul>
    </section>
  );
}
```

The returns, for both pages, come from the push. `watchReturnsView` returns the function that stops
it, which is what an effect's cleanup wants. A staff member decides a return with the machine's own
hook, opened by its id: `can` asks the twin whether the move is allowed, as on the checkout page.

`web/src/Returns.tsx`:

```tsx file=web/src/Returns.tsx
import { useEffect, useState } from "react";
import { MyOrders } from "./MyOrders";
import { useOrderReturn, watchReturnsView, type ReturnsViewResult } from "./trax/index.g";

type Return = ReturnsViewResult["orderReturn"][number];

// The returns view, as the hub pushes it: the whole view at once, then again whenever a return the
// signed-in person may see is written. A customer is pushed their own; staff, every customer's.
function useReturns(): Return[] {
  const [returns, setReturns] = useState<Return[]>([]);
  useEffect(() => watchReturnsView((view) => setReturns(view.orderReturn)), []);
  return returns;
}

export function MyReturns() {
  const returns = useReturns();
  return (
    <section>
      <h2>Your returns</h2>
      <ul>
        {returns.map((r) => (
          <li key={r.id}>
            {r.reason ?? "No reason yet"}: {r.status}
          </li>
        ))}
      </ul>
    </section>
  );
}

// Staff see every order and every customer's returns, and decide the returns the check could not.
export function StaffReturns() {
  const returns = useReturns();
  const waiting = returns.filter((r) => r.status === "Not checked yet");
  return (
    <section>
      <h2>Waiting for you</h2>
      {waiting.length === 0 && <p>Nothing waits for a decision.</p>}
      <ul>
        {waiting.map((r) => (
          <Decide key={r.id} id={r.id} reason={r.reason} />
        ))}
      </ul>
      <MyOrders title="Every order" />
      <h2>Every return</h2>
      <ul>
        {returns.map((r) => (
          <li key={r.id}>
            {r.reason ?? "No reason yet"}: {r.status}
          </li>
        ))}
      </ul>
    </section>
  );
}

// One return waiting for staff. Accept and Refuse are the moves the features let staff make on a
// customer's return; the hub refuses any other.
function Decide({ id, reason }: { id: string; reason: string | null }) {
  const { can, send, pending } = useOrderReturn({ id });
  return (
    <li>
      {reason}{" "}
      <button disabled={pending || !can("Accept")} onClick={() => send("Accept")}>
        Accept
      </button>
      <button disabled={pending || !can("Refuse")} onClick={() => send("Refuse")}>
        Refuse
      </button>
    </li>
  );
}
```

Ada's page lists her returns under her orders:

`web/src/App.tsx`:

```tsx file=web/src/App.tsx
import { useState } from "react";
import { Catalogue } from "./Catalogue";
import { addToCart, Checkout } from "./Checkout";
import { MyOrders } from "./MyOrders";
import { OrderProgress } from "./OrderProgress";
import { MyReturns } from "./Returns";
import { useRememberedCheckout } from "./trax/index.g";

export function App() {
  // The run of the order bought last with "Buy one now", followed until it ends.
  const [runId, setRunId] = useState<string | null>(null);
  // The customer's checkout, the same one across visits.
  const checkout = useRememberedCheckout();

  return (
    <main>
      <h1>Shopfront</h1>
      <Catalogue
        onPlaced={setRunId}
        onAdd={checkout.can("SetLines", { lines: [] }) ? (sku) => addToCart(checkout, sku) : undefined}
      />
      <Checkout checkout={checkout} />
      {runId && <OrderProgress runId={runId} />}
      <MyOrders key={runId} />
      <MyReturns />
    </main>
  );
}
```

Start the hub, the worker and the storefront, and open `http://localhost:5173/?staff` beside Ada's
window. Each return Ada sends shows up on the staff page as the check moves it, without a reload.
One the check could not decide waits under "Waiting for you"; accept it, and Ada's page shows
"Being refunded", then "Accepted" once the refund is scheduled.

## SDK Reference

> [Views](/docs/sdk-reference/graphql-api/views) | [trax client](/docs/reference/cli) | [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest) | [Generated clients](/docs/statemachine/call-a-machine-from-typescript)

---

Next: [21.4 Test it](/docs/book/staff-decide-returns/test-it)
