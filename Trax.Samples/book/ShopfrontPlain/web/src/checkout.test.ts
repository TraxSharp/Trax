import { describe, expect, it } from "vitest";
import { CheckoutController, type CheckoutServer } from "./api/checkout";
import type { CheckoutContext, CheckoutEvent, CheckoutSnapshot } from "./api/types";

// A server that answers with `snapshot`, records the events it is sent, and never answers one, so
// what the page shows is the controller's prediction.
function host(snapshot: CheckoutSnapshot) {
  const events: { event: CheckoutEvent; input: object }[] = [];
  const server: CheckoutServer = {
    start: async () => snapshot,
    get: async () => snapshot,
    send: async (_id, event, input) => {
      events.push({ event, input });
      return new Promise(() => {});
    },
  };
  return { server, events };
}

async function open(context: CheckoutContext) {
  const { server, events } = host({ id: "c-1", revision: 1, state: "Cart", context });
  const controller = new CheckoutController(server);
  await controller.start();
  return { controller, events };
}

describe("the checkout's rules in the page", () => {
  it("will not take an address for an empty cart", async () => {
    const { controller } = await open({ lines: [] });

    expect(controller.can("SetAddress", { address: "1 Main St" })).toBe(false);
    controller.dispose();
  });

  it("takes an address once the cart has something in it", async () => {
    const { controller } = await open({ lines: [{ sku: "MUG", quantity: 2 }] });

    expect(controller.can("SetAddress", { address: "1 Main St" })).toBe(true);
    expect(controller.can("SetAddress", { address: "" })).toBe(false);
    controller.dispose();
  });

  it("shows new lines at once, and sends the server the event", async () => {
    const { controller, events } = await open({ lines: [] });

    void controller.send("SetLines", { lines: [{ sku: "MUG", quantity: 1 }] });
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(controller.get().snapshot?.context).toEqual({ lines: [{ sku: "MUG", quantity: 1 }] });
    expect(events).toHaveLength(1);
    expect(events[0]).toEqual({ event: "SetLines", input: { lines: [{ sku: "MUG", quantity: 1 }] } });
    controller.dispose();
  });
});
