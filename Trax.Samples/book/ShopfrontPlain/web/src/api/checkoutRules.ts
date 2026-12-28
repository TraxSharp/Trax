import type { CheckoutContext, CheckoutEvent, CheckoutInputs, CheckoutSnapshot, CheckoutState, Problem } from "./types";

// The checkout's rules, copied by hand from CheckoutRules.cs, so the page offers only what the hub
// would take and shows a move before the hub answers. The hub still decides; when the two copies
// disagree, the hub's refusal rolls the page back.

// An event with its input, so a switch on the event narrows the input.
export type CheckoutMove = { [E in CheckoutEvent]: { event: E; input: CheckoutInputs[E] } }[CheckoutEvent];

const available: Record<CheckoutState, CheckoutEvent[]> = {
  Cart: ["SetLines", "SetAddress"],
  Address: ["Back", "ChoosePayment"],
  Payment: ["Back", "PlaceOrder"],
  Placing: [],
  Placed: ["Track"],
  Failed: ["Retry"],
  Shipping: [],
  Delivered: [],
  Abandoned: ["StartOver"],
};

// States the hub moves the checkout out of on its own: the page reads them again until it does.
export const WAITING: CheckoutState[] = ["Placing", "Shipping"];

// What the hub would answer, or null when it would take the move.
export function refusal(snapshot: CheckoutSnapshot, move: CheckoutMove): Problem | null {
  const { state, context } = snapshot;
  if (!available[state].includes(move.event))
    return { code: "NO_TRANSITION", message: `No transition from '${state}' on '${move.event}'.` };
  if (move.event === "SetAddress" && (!context.lines?.length || !move.input.address))
    return { code: "GUARD_FAILED", message: "Put something in the cart and give an address to send it to." };
  if (move.event === "ChoosePayment" && !move.input.paymentToken)
    return { code: "GUARD_FAILED", message: "Choose how to pay." };
  return null;
}

// Where a move the hub takes leaves the checkout. The order's and the parcel's ids come from the hub.
export function predict(
  { state, context }: CheckoutSnapshot,
  move: CheckoutMove,
): { state: CheckoutState; context: CheckoutContext } {
  switch (move.event) {
    case "SetLines":
      return { state: "Cart", context: { ...context, lines: move.input.lines } };
    case "SetAddress":
      return { state: "Address", context: { ...context, address: move.input.address } };
    case "Back":
      return { state: state === "Payment" ? "Address" : "Cart", context };
    case "ChoosePayment":
      return { state: "Payment", context: { ...context, paymentToken: move.input.paymentToken } };
    case "PlaceOrder":
    case "Retry":
      return { state: "Placing", context };
    case "Track":
      return { state: "Shipping", context };
    case "StartOver":
      return { state: "Cart", context: { ...context, lines: null, address: null, paymentToken: null } };
  }
}
