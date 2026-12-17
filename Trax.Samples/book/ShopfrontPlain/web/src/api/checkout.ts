import { predict, refusal, WAITING, type CheckoutMove } from "./checkoutRules";
import { call, toProblem } from "./http";
import type { Checkout, CheckoutEvent, CheckoutInputs, CheckoutSnapshot, Problem } from "./types";

// The hub's checkout endpoints, behind an interface so a test can stand in for them.
export interface CheckoutServer {
  start(): Promise<CheckoutSnapshot>;
  get(id: string): Promise<CheckoutSnapshot>;
  send(id: string, event: CheckoutEvent, input: object): Promise<CheckoutSnapshot>;
}

const path = (id: string) => `/api/checkouts/${encodeURIComponent(id)}`;

export const httpCheckoutServer: CheckoutServer = {
  start: () => call<Checkout>("POST", "/api/checkouts"),
  get: (id) => call<Checkout>("GET", path(id)),
  send: (id, event, input) => call<Checkout>("POST", `${path(id)}/${event}`, input),
};

export type CheckoutView = {
  status: "loading" | "ready" | "error";
  // The hub's last answer, with the moves still on their way to it applied on top.
  snapshot: CheckoutSnapshot | null;
  // True while a move is on its way.
  pending: boolean;
  // Why the last move was refused, by the page or by the hub.
  problem: Problem | null;
  // Why the checkout could not be opened.
  error: Problem | null;
};

// The arguments after the event: its input, or none for an event that carries none.
export type MoveArgs<E extends CheckoutEvent> = CheckoutInputs[E] extends undefined ? [] : [CheckoutInputs[E]];

const POLL_MS = 1000;

const moveOf = <E extends CheckoutEvent>(event: E, args: MoveArgs<E>) =>
  ({ event, input: args[0] }) as CheckoutMove;

// One checkout: opens it, shows each move at once, sends the moves to the hub one at a time, rolls
// back what the hub refuses, and reads the checkout again while the hub is due to move it.
export class CheckoutController {
  private readonly server: CheckoutServer;
  private id: string | null;
  private view: CheckoutView = { status: "loading", snapshot: null, pending: false, problem: null, error: null };
  private confirmed: CheckoutSnapshot | null = null;
  private inFlight = 0;
  private queue: Promise<void> = Promise.resolve();
  private readonly listeners = new Set<() => void>();
  private poll: ReturnType<typeof setTimeout> | undefined;
  private disposed = false;

  constructor(server: CheckoutServer, id: string | null = null) {
    this.server = server;
    this.id = id;
  }

  // Opens the checkout with the id given, or starts one.
  async start(): Promise<void> {
    this.disposed = false;
    try {
      this.confirm(this.id === null ? await this.server.start() : await this.server.get(this.id));
    } catch (e) {
      this.update({ status: "error", error: toProblem(e) });
    }
  }

  get = (): CheckoutView => this.view;

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  can<E extends CheckoutEvent>(event: E, ...input: MoveArgs<E>): boolean {
    const snapshot = this.view.snapshot;
    return snapshot !== null && refusal(snapshot, moveOf(event, input)) === null;
  }

  send<E extends CheckoutEvent>(event: E, ...input: MoveArgs<E>): Promise<void> {
    const snapshot = this.view.snapshot;
    if (snapshot === null) return Promise.resolve();
    const move = moveOf(event, input);
    const refused = refusal(snapshot, move);
    if (refused !== null) {
      this.update({ problem: refused });
      return Promise.resolve();
    }

    this.inFlight++;
    this.update({ snapshot: { ...snapshot, ...predict(snapshot, move) }, pending: true, problem: null });
    this.queue = this.queue
      .then(() => this.server.send(snapshot.id, move.event, move.input ?? {}))
      .then(
        (answer) => this.settle(answer, null),
        (e: unknown) => this.settle(null, toProblem(e)),
      );
    return this.queue;
  }

  dispose(): void {
    this.disposed = true;
    clearTimeout(this.poll);
  }

  private settle(answer: CheckoutSnapshot | null, problem: Problem | null) {
    this.inFlight--;
    if (answer !== null) this.confirmed = answer;
    if (problem !== null) this.update({ snapshot: this.confirmed, problem });
    if (this.inFlight > 0) return;
    this.update({ snapshot: this.confirmed, pending: false });
    // Refused because it moved on elsewhere: show where it is now.
    if (problem?.code === "CONFLICT" || problem?.code === "NO_TRANSITION") void this.refresh();
    else this.schedulePoll();
  }

  private confirm(snapshot: CheckoutSnapshot) {
    this.confirmed = snapshot;
    this.id = snapshot.id;
    this.update({ status: "ready", snapshot, error: null });
    this.schedulePoll();
  }

  private async refresh() {
    if (this.disposed || this.id === null) return;
    try {
      const answer = await this.server.get(this.id);
      if (this.inFlight === 0 && !this.disposed) return this.confirm(answer);
    } catch {
      // Read it again on the next round.
    }
    this.schedulePoll();
  }

  private schedulePoll() {
    clearTimeout(this.poll);
    if (this.disposed || this.confirmed === null || !WAITING.includes(this.confirmed.state)) return;
    this.poll = setTimeout(() => void this.refresh(), POLL_MS);
  }

  private update(change: Partial<CheckoutView>) {
    this.view = { ...this.view, ...change };
    this.listeners.forEach((listener) => listener());
  }
}
