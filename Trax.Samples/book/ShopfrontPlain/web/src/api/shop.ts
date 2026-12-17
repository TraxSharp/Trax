import { call } from "./http";
import type { Order, PlacedOrder, PlaceOrderInput, Product, Run } from "./types";

export const catalogue = () => call<Product[]>("GET", "/api/products");

// The caller's own orders; staff get everyone's.
export const myOrders = () => call<Order[]>("GET", "/api/orders");

export const placeOrder = (input: PlaceOrderInput) => call<PlacedOrder>("POST", "/api/orders", input);

export const readRun = (runId: string) => call<Run>("GET", `/api/runs/${encodeURIComponent(runId)}`);
