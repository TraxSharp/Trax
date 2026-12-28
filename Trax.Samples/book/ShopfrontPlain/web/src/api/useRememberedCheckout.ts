import { useEffect, useMemo, useState, useSyncExternalStore } from "react";
import { CheckoutController, httpCheckoutServer, type CheckoutServer } from "./checkout";
import { apiConnection } from "./http";
import type { CheckoutSnapshot } from "./types";

// A start in flight, per remembered key, so a component mounted twice (React's StrictMode does it)
// starts one checkout and not two.
const starting = new Map<string, Promise<CheckoutSnapshot>>();

function remembering(key: string): CheckoutServer {
  return {
    ...httpCheckoutServer,
    start: () => {
      let started = starting.get(key);
      if (started === undefined) {
        started = httpCheckoutServer
          .start()
          .then((snapshot) => {
            localStorage.setItem(key, snapshot.id);
            return snapshot;
          })
          .finally(() => starting.delete(key));
        starting.set(key, started);
      }
      return started;
    },
  };
}

// The signed-in customer's checkout, the same one across visits: its id is kept in this browser,
// under a key per user, and a checkout is started when there is none. `forget` drops it, and the
// next render starts a new one.
export function useRememberedCheckout() {
  const key = `shopfront.checkout.${encodeURIComponent(apiConnection().user)}`;
  const [round, setRound] = useState(0);
  // A new controller per user and per forget.
  const controller = useMemo(
    () => new CheckoutController(remembering(key), localStorage.getItem(key)),
    [key, round],
  );

  useEffect(() => {
    void controller.start();
    return () => controller.dispose();
  }, [controller]);

  const view = useSyncExternalStore(controller.subscribe, controller.get);
  return {
    ...view,
    state: view.snapshot?.state,
    context: view.snapshot?.context,
    send: controller.send.bind(controller),
    can: controller.can.bind(controller),
    forget: () => {
      localStorage.removeItem(key);
      setRound((r) => r + 1);
    },
  };
}
