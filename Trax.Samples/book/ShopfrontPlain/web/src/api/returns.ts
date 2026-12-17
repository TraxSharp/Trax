import { call } from "./http";
import type { OrderReturn, ReturnRow } from "./types";

// The customer's returns. A refused call throws an ApiError with the hub's code and message.

const path = (id: string) => `/api/returns/${encodeURIComponent(id)}`;

export const startReturn = () => call<OrderReturn>("POST", "/api/returns");

export const getReturn = (id: string) => call<OrderReturn>("GET", path(id));

export const describeReturn = (id: string, orderId: string, reason: string) =>
  call<OrderReturn>("POST", `${path(id)}/describe`, { orderId, reason });

export const sendReturn = (id: string) => call<OrderReturn>("POST", `${path(id)}/send`);

// The "returns" view: the caller's returns, newest first.
export const listReturns = () => call<ReturnRow[]>("GET", "/api/returns");
