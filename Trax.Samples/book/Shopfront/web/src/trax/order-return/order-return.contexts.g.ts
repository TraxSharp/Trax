// AUTO-GENERATED from order-return.ir.json by generateContextTypes. Do not edit by hand.

export type OrderReturnState = "Accepted" | "Checking" | "Declined" | "Draft" | "Refunding" | "Refused" | "Unchecked";
export type OrderReturnTrigger = "Accept" | "Describe" | "Refuse" | "Send";
export type OrderReturnOutcome = "Checking.cancelled" | "Checking.done" | "Checking.failed" | "Refunding.cancelled" | "Refunding.done" | "Refunding.failed";

export type OrderReturnAcceptedContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnCheckingContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnDeclinedContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnDraftContext = {
  orderId: string;
  reason: string;
};

export type OrderReturnRefundingContext = {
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
  Declined: OrderReturnDeclinedContext;
  Draft: OrderReturnDraftContext;
  Refunding: OrderReturnRefundingContext;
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

export type OrderReturnRefundingDoneOutput = {
  accepted: boolean;
};

export type OrderReturnInputs = {
  Accept: undefined;
  Describe: OrderReturnDescribeInput;
  Refuse: undefined;
  Send: undefined;
  "Checking.cancelled": undefined;
  "Checking.done": OrderReturnCheckingDoneOutput;
  "Checking.failed": undefined;
  "Refunding.cancelled": undefined;
  "Refunding.done": OrderReturnRefundingDoneOutput;
  "Refunding.failed": undefined;
};

export type OrderReturnSpec = {
  states: OrderReturnContexts;
  triggers: OrderReturnInputs;
};
