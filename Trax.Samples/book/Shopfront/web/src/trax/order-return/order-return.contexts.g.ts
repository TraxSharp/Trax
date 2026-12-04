// AUTO-GENERATED from order-return.ir.json by generateContextTypes. Do not edit by hand.

export type OrderReturnState = "Accepted" | "Checking" | "Draft" | "Refused" | "Unchecked";
export type OrderReturnTrigger = "Describe" | "Send";
export type OrderReturnOutcome = "Checking.cancelled" | "Checking.done" | "Checking.failed";

export type OrderReturnAcceptedContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnCheckingContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnDraftContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnRefusedContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnUncheckedContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnContexts = {
  Accepted: OrderReturnAcceptedContext;
  Checking: OrderReturnCheckingContext;
  Draft: OrderReturnDraftContext;
  Refused: OrderReturnRefusedContext;
  Unchecked: OrderReturnUncheckedContext;
};

export type OrderReturnDescribeInput = {
  orderId: string;
  reason: string;
};

export type OrderReturnCheckingDoneOutput = {
  accepted: boolean;
};

export type OrderReturnInputs = {
  Describe: OrderReturnDescribeInput;
  Send: undefined;
  "Checking.cancelled": undefined;
  "Checking.done": OrderReturnCheckingDoneOutput;
  "Checking.failed": undefined;
};

export type OrderReturnSpec = {
  states: OrderReturnContexts;
  triggers: OrderReturnInputs;
};
