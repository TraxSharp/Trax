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
