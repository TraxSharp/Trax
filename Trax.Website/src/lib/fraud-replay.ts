// Plays back the shop's fraud check on three first orders (src/data/fraud-recordings.json, written by
// Trax.Samples/book/ShopfrontRecordings in the test runner). Each recording is a real checkout: the steps placing the
// order ran, timed as the hub recorded them, and the decision the run stored: the live rule's answer, the way the
// order went on it, and the stricter candidate rule's answer beside it. Only the part from Place order on is played.

export interface FraudEvent {
  t: number;
  kind: string;
  step?: string;
  stepKind?: string;
  status?: string;
  state?: string;
}

/** The decision as the run stored it. live and candidate are how likely each rule said yes, 0 or 1 for a rule. */
export interface Decision {
  question: string;
  live: number;
  took: string;
  candidate: number;
  agrees: boolean;
}

export interface FraudScenario {
  key: string;
  title: string;
  caption: string;
  end: "Placed" | "Failed";
  cart: { lines: { sku: string; name: string; quantity: number; unitPrice: number }[]; total: number };
  decision: Decision;
  events: FraudEvent[];
}

export interface FraudRecordings {
  recordedAt: string;
  scenarios: FraudScenario[];
}

/** The rules, in the shop's own numbers: FraudRules.cs and StricterFraudRules.cs (a test holds them to the files). */
export const LIVE_FROM = 100;
export const CANDIDATE_FROM = 60;

export type StepState = "idle" | "running" | "done" | "failed";

export interface ShownStep {
  key: string;
  label: string;
  state: StepState;
}

const LABELS: Record<string, string> = {
  PriceCartJunction: "Price the cart",
  AssessRiskJunction: "Fraud check",
  ReserveStockJunction: "Reserve stock",
  TakePaymentJunction: "Take payment",
  ConfirmOrderJunction: "Confirm",
  RefuseOrderJunction: "Refuse the order",
};

export const held = (s: FraudScenario) => s.decision.live >= 0.5;

/** The steps the order goes through, in order: the check, then the path the live rule's answer sends it down. */
export function pathOf(s: FraudScenario): string[] {
  const after = held(s) ? ["RefuseOrderJunction"] : ["ReserveStockJunction", "TakePaymentJunction", "ConfirmOrderJunction"];
  return ["PriceCartJunction", "AssessRiskJunction", ...after];
}

/** When Place order was pressed: the push that moved the checkout to Placing. Playback starts here. */
export function startOf(s: FraudScenario): number {
  return s.events.find((e) => e.kind === "push" && e.state === "Placing")?.t ?? 0;
}

/** How long the playback runs, from Place order to the last push. */
export function durationOf(s: FraudScenario): number {
  const pushes = s.events.filter((e) => e.kind === "push");
  return (pushes.at(-1)?.t ?? 0) - startOf(s);
}

function stepEvent(s: FraudScenario, step: string, statuses: string[]): FraudEvent | undefined {
  return s.events.find((e) => e.kind === "junction" && e.stepKind === "JUNCTION" && e.step === step && statuses.includes(e.status ?? ""));
}

/** Each step of the path as it stood `elapsed` ms after Place order. */
export function stepsAt(s: FraudScenario, elapsed: number): ShownStep[] {
  const now = startOf(s) + elapsed;
  return pathOf(s).map((key) => {
    const started = stepEvent(s, key, ["running"]);
    const ended = stepEvent(s, key, ["completed", "failed"]);
    let state: StepState = "idle";
    if (ended && ended.t <= now) state = ended.status === "failed" ? "failed" : "done";
    else if (started && started.t <= now) state = "running";
    return { key, label: LABELS[key] ?? key, state };
  });
}

/** Whether the decision has been made by `elapsed`: the gate's question answered. */
export function decidedAt(s: FraudScenario, elapsed: number): boolean {
  const asked = s.events.find((e) => e.kind === "junction" && e.stepKind === "YES_NO" && e.status === "completed");
  return asked != null && asked.t <= startOf(s) + elapsed;
}

/** What the checkout ended in, once both screens were told. */
export function endedAt(s: FraudScenario, elapsed: number): string | null {
  const last = s.events.filter((e) => e.kind === "push").at(-1);
  return last && last.t <= startOf(s) + elapsed ? (last.state ?? null) : null;
}

export const money = (n: number) => `$${n.toFixed(2)}`;
