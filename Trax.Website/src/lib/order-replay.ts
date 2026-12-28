// Plays back the shop's checkout (src/data/order-recordings.json): what the shop's hub sent the customer's laptop and
// her phone while a CheckoutMachine took her order, and the steps of the workflow it ran, with the time each thing
// arrived. The recorder in Trax.Samples/book/ShopfrontRecordings writes it. Everything the page shows at a moment is
// worked out from the events that had arrived by then, so this file holds no state of its own.
//
// The recording is read defensively: fields and kinds of event it does not know are ignored, and a missing one leaves
// its part blank.

import { HUE } from "./hue.ts";

export type ScenarioKey = "order" | "declined" | "out-of-stock" | "pressed-twice";

export type TimedEvent = { t: number; gap?: number } & (
  | { kind: "request"; operation: string; requestId: string; label: string }
  | {
      kind: "answer";
      operation: string;
      requestId: string;
      ms: number;
      revision: number | null;
      state: string | null;
      problem: { code: string; message: string } | null;
      replayed?: boolean;
    }
  | { kind: "push"; screen: "laptop" | "phone"; revision: number; state: string }
  | { kind: "junction"; attempt: number; step: string; status: "running" | "completed" | "failed"; message?: string }
);

export interface CartLine {
  sku: string;
  name: string;
  quantity: number;
  unitPrice: number;
}

export interface Cart {
  lines: CartLine[];
  total: number;
}

export interface Scenario {
  key: ScenarioKey;
  title: string;
  caption: string;
  /** The state the checkout ends in. */
  end?: string;
  /** The cart as the shop priced it. */
  cart?: Cart;
  /** What the recorder changed in the shop to make the scenario happen, when it changed anything. */
  injected?: string | null;
  /** The workflow's steps are spread out to be watched: how long it really took, and how long it is shown for. */
  slowed?: { realMs: number; shownMs: number } | null;
  events: TimedEvent[];
}

export interface OrderRecordings {
  recordedAt: string;
  source: { file: string; code: string };
  lines: Record<string, number>;
  train: { name: string; steps: string[]; source?: { file: string; code: string } };
  scenarios: Scenario[];
}

export type Tone = "running" | "done" | "failed" | "waiting" | "idle";

/** The stages of a checkout as its customer sees them: shopping, then each step of placing the order, then the end. */
export type Stage = "shopping" | "price" | "fraud" | "stock" | "payment" | "confirm" | "placed" | "failed";

/**
 * One quiet colour per stage, used wherever that stage appears: its timeline box, the code line lit while it acts,
 * and the phone. Low saturation, none louder than the site's green.
 */
export const STAGES: Record<Stage, { label: string; color: string }> = {
  shopping: { label: "Checking out", color: HUE.slate },
  price: { label: "Pricing", color: HUE.gold },
  fraud: { label: "Fraud check", color: HUE.steel },
  stock: { label: "Reserving stock", color: HUE.copper },
  payment: { label: "Taking payment", color: HUE.violet },
  confirm: { label: "Confirming", color: HUE.teal },
  placed: { label: "Placed", color: HUE.greenDeep },
  failed: { label: "Failed", color: HUE.rose },
};

const STEP_STAGE: Record<string, Stage> = {
  PriceCartJunction: "price",
  AssessRiskJunction: "fraud",
  ReserveStockJunction: "stock",
  TakePaymentJunction: "payment",
  ConfirmOrderJunction: "confirm",
};

/** A step's name in plain words, for the timeline. */
export const STEP_LABEL: Record<string, string> = {
  PriceCartJunction: "Price the cart",
  AssessRiskJunction: "Fraud check",
  ReserveStockJunction: "Reserve stock",
  TakePaymentJunction: "Take payment",
  ConfirmOrderJunction: "Confirm",
};

const STATE_STAGE: Record<string, Stage> = {
  Cart: "shopping",
  Address: "shopping",
  Payment: "shopping",
  Placing: "price",
  Placed: "placed",
  Failed: "failed",
};

export const stageOfStep = (step: string): Stage => STEP_STAGE[step] ?? "price";
export const stageOfState = (state: string): Stage => STATE_STAGE[state] ?? "shopping";
export const labelOfStep = (step: string): string => STEP_LABEL[step] ?? step;

/** The machine's states, in the order a checkout passes them. */
export const STATES = ["Cart", "Address", "Payment", "Placing", "Placed", "Failed"];
const SHOPPING = new Set(["Cart", "Address", "Payment"]);
const ENDS = new Set(["Placed", "Failed"]);

export const money = (amount: number | undefined) => (typeof amount === "number" ? `$${amount.toFixed(2)}` : "");

/** The cart in a few words: "2 × Mug", "1 × Mug and 1 × Cap". */
export function cartText(cart: Cart | undefined): string {
  const lines = Array.isArray(cart?.lines) ? cart.lines : [];
  return lines.map((l) => `${l.quantity} × ${l.name}`).join(" and ");
}

// The phone's clock: the recording starts at 7:42 PM.
const CLOCK_START = (19 * 60 + 42) * 60 * 1000;

export function clockText(ms: number): string {
  const minutes = Math.floor((CLOCK_START + ms) / 60000) % (24 * 60);
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return `${h % 12 || 12}:${String(m).padStart(2, "0")} ${h < 12 ? "AM" : "PM"}`;
}

/** One notification on the phone, in plain words. `t` is when it arrived, in ms from the start. */
export interface PhoneLine {
  key: string;
  t: number;
  clock: string;
  text: string;
  stage: Stage;
}

/** A stretch of time on the timeline: a state the checkout was in, or one try of one step. */
export interface Span {
  key: string;
  label: string;
  from: number;
  to: number | null;
  tone: Tone;
  title?: string;
  /** The run's attempt, for a step. */
  attempt?: number;
}

export interface View {
  /** The machine's state as the laptop last heard it. */
  state: string | null;
  revision: number | null;
  phone: {
    status: string;
    detail: string;
    stage: Stage | null;
    lines: PhoneLine[];
    /** The machine's states as dots: the ones it passed, the one it is in, the ones still ahead. */
    machine: { label: string; stage: Stage; at: "done" | "current" | "ahead" }[];
  };
  /** The code line to light (1-based, the file's numbering), how, and the stage acting. */
  lit: { line: number; tone: Tone; stage: Stage } | null;
  /** While the order's workflow runs: the step acting, and how, for the workflow's own code. */
  trainLit: { step: string; tone: Tone; stage: Stage } | null;
  /** What the laptop says about the last thing it sent: a refusal, or a press answered from an earlier one. */
  note: string | null;
  progress: { label: string; tone: Tone; stage: Stage }[];
  states: Span[];
  junctions: Span[];
  /** Where the workflow joins the machine: when it started, and when its outcome moved the checkout, and to what. */
  link: { start: number; outcome: { t: number; state: string; text: string } | null } | null;
  run: { status: string; tone: Tone } | null;
  finished: boolean;
}

/** What the phone says while each step runs. */
const STATUS: Record<string, string> = {
  PriceCartJunction: "Pricing your cart",
  AssessRiskJunction: "Checking the order",
  ReserveStockJunction: "Setting your items aside",
  TakePaymentJunction: "Taking payment",
  ConfirmOrderJunction: "Confirming your order",
};

const STATE_STATUS: Record<string, string> = {
  Cart: "In your cart",
  Address: "Address added",
  Payment: "Ready to pay",
  Placing: "Placing your order",
  Placed: "Order placed",
  Failed: "Not placed",
};

/** The steps the recording's workflow shows, in order. */
const stepsOf = (recordings: OrderRecordings) => (Array.isArray(recordings.train?.steps) ? recordings.train.steps : []);

const KINDS = new Set(["request", "answer", "push", "junction"]);

/**
 * The scenario's events in time order, with anything malformed, any kind the player does not show (the run's own
 * progress stream, its summary) and any step the page does not show, dropped.
 */
export function eventsOf(scenario: Scenario | undefined, steps?: string[]): TimedEvent[] {
  const events = Array.isArray(scenario?.events) ? scenario.events : [];
  return events
    .filter((e) => e && typeof e.t === "number" && KINDS.has(e.kind))
    .filter((e) => !steps || e.kind !== "junction" || steps.includes(e.step))
    .sort((a, b) => a.t - b.t);
}

/** What the page says while the slowed-down workflow plays: how long it really took. */
export function slowedText(scenario: Scenario | undefined): string | null {
  const slowed = scenario?.slowed;
  if (!slowed || typeof slowed.realMs !== "number") return null;
  return `The workflow took ${slowed.realMs} ms on the server. It is shown slowed down so each step can be seen.`;
}

/** When the scenario's last event arrives. */
export function durationOf(scenario: Scenario | undefined): number {
  const events = eventsOf(scenario);
  return events.length ? events[events.length - 1].t : 0;
}

/** Everything the page shows `now` ms into the scenario. */
export function viewAt(recordings: OrderRecordings, scenario: Scenario | undefined, now: number): View {
  const order = stepsOf(recordings);
  const all = eventsOf(scenario, order);
  const events = all.filter((e) => e.t <= now);
  const lines = recordings.lines ?? {};
  const cart = scenario?.cart;

  let state: string | null = null;
  let revision: number | null = null;
  let phoneState: string | null = null;
  let litKey = null as string | null;
  let note: string | null = null;
  // Assigned inside the loop below, so typed by a cast rather than narrowed to null.
  let lastJunction = null as Extract<TimedEvent, { kind: "junction" }> | null;
  let attempts = 0;
  let failure = null as string | null;
  const phoneLines: PhoneLine[] = [];
  const states: Span[] = [];
  const junctions: Span[] = [];
  const sent = new Set<string>();
  let outcome = null as { t: number; state: string; text: string } | null;

  const notify = (key: string, t: number, text: string, stage: Stage) => phoneLines.push({ key, t, clock: clockText(t), text, stage });
  const paid = () => junctions.some((x) => x.label === "TakePaymentJunction" && x.tone === "done");
  const enter = (s: string, t: number) => {
    const open = states[states.length - 1];
    if (open?.label === s) return;
    if (open) open.to = t;
    states.push({ key: `${s}-${t}`, label: s, from: t, to: null, tone: "running" });
    if (junctions.length && ENDS.has(s))
      outcome = { t, state: s, text: s === "Failed" ? "failed, so Failed" : "its outcome moves the checkout" };
  };

  events.forEach((e, i) => {
    const key = `${i}`;
    switch (e.kind) {
      case "request": {
        // A request sent again under the same id acts on nothing: the shop answers it from the first.
        if (!sent.has(e.requestId)) litKey = `event:${e.operation}`;
        sent.add(e.requestId);
        break;
      }
      case "answer": {
        if (e.replayed) {
          note = "Place order was pressed again. The shop answered that press from the first one: one order, one payment.";
          break;
        }
        if (e.problem) {
          note = e.problem.message;
          break;
        }
        if (e.revision != null && (revision == null || e.revision >= revision)) revision = e.revision;
        if (e.state && state !== e.state) {
          state = e.state;
          enter(e.state, e.t);
          litKey = `state:${e.state}`;
        }
        break;
      }
      case "push": {
        if (e.screen === "phone") {
          const was = phoneState;
          phoneState = e.state;
          const text =
            e.state === "Cart"
              ? was && cart
                ? `${cartText(cart)} in your cart`
                : null
              : was === e.state
                ? null
                : e.state === "Address"
                  ? "Address added"
                  : e.state === "Payment"
                    ? "Card added"
                    : e.state === "Placing"
                      ? "Order sent to the shop"
                      : e.state === "Placed"
                        ? "Order placed. Thank you."
                        : e.state === "Failed"
                          ? `Not placed. ${failure ?? ""} ${paid() ? "" : "You were not charged."}`.replace(/\s+/g, " ").trim()
                          : e.state;
          if (text) notify(key, e.t, text, stageOfState(e.state));
        }
        if (revision == null || e.revision >= revision) {
          revision = e.revision;
          if (state !== e.state) {
            state = e.state;
            enter(e.state, e.t);
            litKey = `state:${e.state}`;
          }
        }
        break;
      }
      case "junction": {
        lastJunction = e;
        attempts = Math.max(attempts, e.attempt);
        litKey = "invoke";
        if (e.status === "running") {
          junctions.push({ key: `${e.attempt}-${e.step}-${e.t}`, label: e.step, from: e.t, to: null, tone: "running", attempt: e.attempt });
        } else {
          const open = [...junctions].reverse().find((j) => j.label === e.step && j.to == null);
          const span = open ?? { key: `${e.attempt}-${e.step}-${e.t}`, label: e.step, from: e.t, to: null, tone: "running" as Tone, attempt: e.attempt };
          if (!open) junctions.push(span);
          span.to = e.t;
          span.tone = e.status === "failed" ? "failed" : "done";
          span.title = [labelOfStep(e.step), e.message].filter(Boolean).join("\n");
          if (e.status === "failed") failure = e.message ?? `${labelOfStep(e.step)} failed.`;
        }
        const done: Record<string, string> = {
          ReserveStockJunction: "Your items are set aside",
          TakePaymentJunction: `Your card was charged ${money(cart?.total)}`.trim(),
        };
        const told = e.status === "completed" ? done[e.step] : undefined;
        if (told) notify(key, e.t, told, stageOfStep(e.step));
        break;
      }
    }
  });

  const finished = events.length === all.length && all.length > 0;
  const ended = state != null && ENDS.has(state);
  const last = states[states.length - 1];
  if (last) {
    last.tone = !ended ? "running" : last.label === "Placed" ? "done" : "failed";
    states.forEach((s) => s !== last && (s.tone = "done"));
  }

  const junctionFailed = lastJunction?.status === "failed";
  const run =
    junctions.length === 0
      ? null
      : state === "Placed"
        ? { status: attempts > 1 ? "Recovered" : "Completed", tone: "done" as Tone }
        : state === "Failed" || junctionFailed
          ? { status: "Failed", tone: "failed" as Tone }
          : { status: attempts > 1 ? `Running, attempt ${attempts}` : "Running", tone: "running" as Tone };

  // The phone's big line: the checkout's state, or while the order is being placed, the step that is running.
  const shown = phoneState;
  let status = shown ? (STATE_STATUS[shown] ?? shown) : "Nothing yet";
  let detail = "";
  let stage: Stage | null = shown ? stageOfState(shown) : null;
  const j = lastJunction;
  const summary = [cartText(cart), money(cart?.total)].filter(Boolean).join(", ");
  if (shown && SHOPPING.has(shown)) detail = summary;
  if (shown === "Placing") {
    detail = summary;
    if (j && j.status !== "failed") {
      const step = j.status === "completed" ? (order[order.indexOf(j.step) + 1] ?? j.step) : j.step;
      status = STATUS[step] ?? status;
      stage = stageOfStep(step);
    }
  }
  if (shown === "Placed") detail = `${summary}. On its way soon.`;
  if (shown === "Failed") detail = [failure, paid() ? "" : "You were not charged."].filter(Boolean).join(" ");

  // The machine as dots: the three steps of checking out, Placing, and how it ended (Placed until it ends otherwise).
  const path = ["Cart", "Address", "Payment", "Placing", shown === "Failed" ? "Failed" : "Placed"];
  const at = shown ? path.indexOf(shown) : -1;
  const machine = path.map((label, i) => ({
    label,
    stage: stageOfState(label),
    at: (i < at ? "done" : i === at ? "current" : "ahead") as "done" | "current" | "ahead",
  }));

  // The lit line follows the last thing that acted; while the workflow runs, that is the line that invokes it.
  const line = litKey ? lines[litKey] : undefined;
  const litTone: Tone =
    state === "Failed" || (litKey === "invoke" && junctionFailed)
      ? "failed"
      : litKey === "invoke" || litKey?.startsWith("event:")
        ? "running"
        : "done";
  const litStage: Stage =
    litTone === "failed"
      ? "failed"
      : litKey === "invoke"
        ? j
          ? stageOfStep(j.step)
          : "price"
        : litKey?.startsWith("state:")
          ? stageOfState(litKey.slice(6))
          : "shopping";

  const payment = [...junctions].reverse().find((x) => x.label === "TakePaymentJunction");
  const progress: { label: string; tone: Tone; stage: Stage }[] = [
    { label: "Checked out", tone: state === "Placing" || ended ? "done" : state ? "running" : "idle", stage: "shopping" },
    {
      label: "Paid",
      tone: !payment ? "idle" : payment.tone === "done" ? "done" : payment.tone === "failed" ? "failed" : "running",
      stage: payment?.tone === "failed" ? "failed" : "payment",
    },
    {
      label: state === "Failed" ? "Not placed" : "Placed",
      tone: state === "Placed" ? "done" : state === "Failed" ? "failed" : "idle",
      stage: state === "Failed" ? "failed" : "placed",
    },
  ];

  return {
    state,
    revision,
    phone: { status, detail, stage, lines: phoneLines, machine },
    lit: typeof line === "number" ? { line, tone: litTone, stage: litStage } : null,
    trainLit:
      litKey === "invoke" && j
        ? {
            step: j.step,
            tone: j.status === "failed" ? "failed" : j.status === "completed" ? "done" : "running",
            stage: j.status === "failed" ? "failed" : stageOfStep(j.step),
          }
        : null,
    note,
    progress,
    states,
    junctions,
    link: junctions.length ? { start: junctions[0].from, outcome } : null,
    run,
    finished,
  };
}

/** One fixed box of the timeline: a state of the checkout or a step of its workflow, filled as far as it got. */
export interface Slot {
  key: string;
  label: string;
  /** How far the box is filled, 0 to 1. */
  fill: number;
  tone: Tone;
  /** Shown when the step is on a later attempt than the first. */
  attempt?: number;
  /** A box the scenario never reached, once it is over. */
  dimmed: boolean;
  stage: Stage;
  title?: string;
}

/** The timeline: drawn in full from the first frame, its boxes filling as the recording reaches them. */
export interface Track {
  machine: Slot[];
  train: Slot[];
  starts: { lit: boolean };
  outcome: { lit: boolean; text: string; tone: Tone };
}

const clamp = (n: number) => (Number.isFinite(n) ? Math.min(1, Math.max(0, n)) : 1);

/** The timeline `now` ms into the scenario; before it starts (a negative `now`), every box is empty. */
export function trackAt(recordings: OrderRecordings, scenario: Scenario | undefined, now: number): Track {
  const duration = durationOf(scenario);
  const final = viewAt(recordings, scenario, duration);
  const finished = scenario != null && now >= duration;
  const steps = stepsOf(recordings);

  // The latest try of each step that had started by now.
  const tryOf = (step: string) => [...final.junctions].reverse().find((j) => j.label === step && j.from <= now);
  const completed = steps.filter((step) => {
    const t = tryOf(step);
    return t && t.tone === "done" && t.to != null && t.to <= now;
  }).length;

  // Placing takes the colour of the step its workflow is on.
  const onNow = [...final.junctions].reverse().find((j) => j.from <= now);
  const machine: Slot[] = STATES.map((name): Omit<Slot, "stage"> => {
    const i = final.states.findIndex((s) => s.label === name);
    const span = final.states[i];
    const next = final.states[i + 1];
    if (!span || now < span.from) return { key: name, label: name, fill: 0, tone: "idle", dimmed: finished };
    if (SHOPPING.has(name)) {
      const end = next?.from ?? span.from;
      return now < end
        ? { key: name, label: name, fill: clamp((now - span.from) / (end - span.from)), tone: "running", dimmed: false }
        : { key: name, label: name, fill: 1, tone: "done", dimmed: false };
    }
    if (name === "Placing") {
      const fill = steps.length ? completed / steps.length : 0;
      if (!next || now < next.from) return { key: name, label: "Placing: waiting for the workflow", fill, tone: "waiting", dimmed: false };
      const failed = next.label === "Failed";
      return { key: name, label: name, fill: failed ? fill : 1, tone: failed ? "failed" : "done", dimmed: false };
    }
    return { key: name, label: name, fill: 1, tone: name === "Failed" ? "failed" : "done", dimmed: false };
  }).map((slot) => ({ ...slot, stage: slot.key === "Placing" && onNow ? stageOfStep(onNow.label) : stageOfState(slot.key) }));

  const train: Slot[] = steps.map((step): Slot => {
    const stage = stageOfStep(step);
    const label = labelOfStep(step);
    const t = tryOf(step);
    if (!t) return { key: step, label, fill: 0, tone: "idle", dimmed: finished, stage };
    // Marked only on a step tried before: the rest of a retried run is simply the run.
    const tried = final.junctions.filter((j) => j.label === step && j.from <= now).length > 1;
    const attempt = tried && t.attempt && t.attempt > 1 ? t.attempt : undefined;
    if (t.to == null || now < t.to)
      return { key: step, label, fill: clamp((now - t.from) / ((t.to ?? now) - t.from)), tone: "running", attempt, dimmed: false, stage };
    return { key: step, label, fill: 1, tone: t.tone, attempt, dimmed: false, title: t.title, stage };
  });

  const outcome = final.link?.outcome;
  return {
    machine,
    train,
    starts: { lit: final.link != null && now >= final.link.start },
    outcome:
      outcome && now >= outcome.t
        ? { lit: true, text: outcome.text, tone: outcome.state === "Failed" ? "failed" : "done" }
        : { lit: false, text: "its outcome moves the checkout", tone: "idle" },
  };
}
