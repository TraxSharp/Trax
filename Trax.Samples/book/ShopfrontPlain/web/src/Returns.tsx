import { useState } from "react";
import { MyOrders } from "./MyOrders";
import { acceptReturn, listEveryReturn, listReturns, refuseReturn } from "./api/returns";
import { useReturns } from "./api/useReturns";
import { ApiError } from "./api/http";

export function MyReturns() {
  const { returns } = useReturns(listReturns);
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
  const { returns, refresh } = useReturns(listEveryReturn);
  const waiting = returns.filter((r) => r.status === "Not checked yet");
  return (
    <section>
      <h2>Waiting for you</h2>
      {waiting.length === 0 && <p>Nothing waits for a decision.</p>}
      <ul>
        {waiting.map((r) => (
          <Decide key={r.id} id={r.id} reason={r.reason} onDecided={refresh} />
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

// One return waiting for staff. The hub refuses a move the return's state no longer allows.
function Decide({ id, reason, onDecided }: { id: string; reason: string | null; onDecided: () => void }) {
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function decide(move: (id: string) => Promise<unknown>) {
    setPending(true);
    try {
      await move(id);
      onDecided();
    } catch (e) {
      setError(e instanceof ApiError ? e.message : "Something went wrong.");
    } finally {
      setPending(false);
    }
  }

  return (
    <li>
      {reason}{" "}
      <button disabled={pending} onClick={() => void decide(acceptReturn)}>
        Accept
      </button>
      <button disabled={pending} onClick={() => void decide(refuseReturn)}>
        Refuse
      </button>
      {error && <span role="alert"> {error}</span>}
    </li>
  );
}
