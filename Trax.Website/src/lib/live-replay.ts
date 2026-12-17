// Plays back one checkout followed live (src/data/live-recordings.json, written by Trax.Samples/book/ShopfrontRecordings
// in the test runner): what the customer's laptop sent, what her laptop and phone were pushed, and what the hub answered
// another signed-in customer who asked to follow and read her checkout by its id.

export interface LiveEvent {
  t: number;
  kind: string;
  gap?: number;
  screen?: string;
  operation?: string;
  label?: string;
  revision?: number | null;
  state?: string | null;
  payload?: unknown;
}

export interface LiveScenario {
  key: string;
  title: string;
  caption: string;
  events: LiveEvent[];
}

export interface LiveRecordings {
  recordedAt: string;
  scenarios: LiveScenario[];
}

export interface Line {
  t: number;
  text: string;
  tone: "sent" | "received" | "refused";
}

export const STATE_LABEL: Record<string, string> = {
  Cart: "In the cart",
  Address: "Address given",
  Payment: "Paying",
  Placing: "Placing the order",
  Placed: "Placed",
  Failed: "Failed",
};

export function durationOf(s: LiveScenario): number {
  return s.events.at(-1)?.t ?? 0;
}

const isOutsider = (e: LiveEvent) => e.screen === "outsider" || e.kind === "outsider";

/** What the customer did, from her laptop, up to `now`. */
export function sentAt(s: LiveScenario, now: number): Line[] {
  return s.events
    .filter((e) => e.t <= now && e.kind === "request" && !isOutsider(e))
    .map((e) => ({ t: e.t, text: e.label ?? "", tone: "sent" as const }));
}

/** What one of her screens was pushed, up to `now`. */
export function pushedAt(s: LiveScenario, screen: "laptop" | "phone", now: number): Line[] {
  return s.events
    .filter((e) => e.t <= now && e.kind === "push" && e.screen === screen)
    .map((e) => ({ t: e.t, text: `${STATE_LABEL[e.state ?? ""] ?? e.state} (revision ${e.revision})`, tone: "received" as const }));
}

/** The hub's answer to the other customer, in words: the problem it sent, or that it sent nothing. */
export function answerText(e: LiveEvent): string {
  const text = JSON.stringify(e.payload ?? null);
  const problem = /"message":"([^"]*)"/.exec(text)?.[1];
  if (problem) return `Refused: "${problem}"`;
  if (/"state":"[A-Z]/.test(text)) return "Sent her checkout";
  return "An empty answer, as for an id that does not exist";
}

/** What the other customer asked for and was answered, up to `now`. */
export function outsiderAt(s: LiveScenario, now: number): Line[] {
  return s.events
    .filter((e) => e.t <= now && isOutsider(e))
    .map((e) =>
      e.kind === "request"
        ? { t: e.t, text: e.label ?? "", tone: "sent" as const }
        : { t: e.t, text: answerText(e), tone: "refused" as const },
    );
}
