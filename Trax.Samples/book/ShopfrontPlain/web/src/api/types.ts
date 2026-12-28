// The hub's request and answer bodies, as its records serialise them. Kept in step with the C# by hand.

export type ProblemCode =
  | "FORBIDDEN"
  | "NOT_FOUND"
  | "INVALID_INPUT"
  | "NO_TRANSITION"
  | "CONFLICT"
  | "GUARD_FAILED"
  | "TRAIN_ERROR"
  | "PERSISTED_OPERATION_REQUIRED"
  // The page's own: the answer carried no problem body.
  | "UNEXPECTED";

export type Problem = { code: ProblemCode; message: string };

export type Product = { sku: string; name: string; price: number; stock: number };

export type Order = { id: string; customerId: string; total: number; placedAt: string };

export type OrderLine = { sku: string; quantity: number };

export type PlaceOrderInput = { lines: OrderLine[]; paymentToken: string };

export type PlacedOrder = {
  runId: string;
  output: { orderId: string; total: number; transactionId: string };
};

export type RunState = "Queued" | "Running" | "Completed" | "Failed" | "Cancelled";

export type RunStep = {
  name: string;
  state: RunState;
  startedAt: string;
  endedAt: string | null;
  failureClass: string | null;
};

export type Run = {
  runId: string;
  name: string;
  state: RunState;
  steps: RunStep[];
  // Why the order was refused, when the refusal was meant for the customer.
  failure: string | null;
};

export type CheckoutState =
  | "Cart"
  | "Address"
  | "Payment"
  | "Placing"
  | "Placed"
  | "Failed"
  | "Shipping"
  | "Delivered"
  | "Abandoned";

// What each event carries.
export type CheckoutInputs = {
  SetLines: { lines: OrderLine[] };
  SetAddress: { address: string };
  Back: undefined;
  ChoosePayment: { paymentToken: string };
  PlaceOrder: undefined;
  Retry: undefined;
  StartOver: undefined;
  Track: undefined;
};

export type CheckoutEvent = keyof CheckoutInputs;

export type CheckoutContext = {
  lines?: OrderLine[] | null;
  address?: string | null;
  paymentToken?: string | null;
  orderId?: string | null;
  parcelId?: string | null;
};

// What the page needs of a checkout. The hub's answer has these and more.
export type CheckoutSnapshot = {
  id: string;
  revision: number;
  state: CheckoutState;
  context: CheckoutContext;
};

export type Checkout = CheckoutSnapshot & {
  dueAt: string | null;
  created: string;
  availableEvents: CheckoutEvent[];
  invokedRunId: string | null;
};

export type ReturnState =
  | "Draft"
  | "Checking"
  | "Accepted"
  | "Refused"
  | "Unchecked"
  | "Refunding"
  | "Declined";

export type OrderReturn = {
  id: string;
  revision: number;
  state: ReturnState;
  orderId: string | null;
  reason: string | null;
  created: string;
  availableMoves: ("Describe" | "Send" | "Accept" | "Refuse")[];
};

// A row of the "returns" view.
export type ReturnRow = {
  id: string;
  status: "Not sent" | "Being checked" | "Accepted" | "Refused" | "Not checked yet" | "Being refunded";
  reason: string | null;
};
