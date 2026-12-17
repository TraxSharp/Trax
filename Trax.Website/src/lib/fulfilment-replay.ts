// Plays back the shop's fulfilment crashing and resuming (src/data/fulfilment-recordings.json, written by
// Trax.Samples/book/ShopfrontRecordings in the test runner). The worker was a process of its own, killed while it
// packed; the hub failed the run after its stale timeout; staff resumed it from its checkpoint as the console does.
// Each step is timed by the start and duration the hub recorded. Every stretch with nothing happening is shortened,
// the minute the hub waited among them, and the event after each says by how much (gap).

export interface FulfilmentEvent {
  t: number;
  kind: string;
  gap?: number;
  run?: number;
  step?: string;
  status?: string;
  state?: string;
  checkpointed?: boolean;
  reason?: string;
  canResume?: boolean;
  label?: string;
  success?: boolean;
  message?: string;
  total?: number;
}

export interface FulfilmentRecording {
  recordedAt: string;
  source: { file: string; code: string };
  labelsBought: number;
  events: FulfilmentEvent[];
}

/** The workflow's steps in the order it runs them; the first two run side by side. */
export const COLUMNS = ["ChooseBoxJunction", "GetCourierRatesJunction", "BuyLabelJunction", "Checkpoint", "PackOrderJunction"] as const;

export const LABELS: Record<string, string> = {
  ChooseBoxJunction: "Choose a box",
  GetCourierRatesJunction: "Get courier rates",
  BuyLabelJunction: "Buy the label",
  Checkpoint: "Keep the label",
  PackOrderJunction: "Pack",
};

export type CellState = "idle" | "running" | "done" | "interrupted" | "skipped";

export function durationOf(r: FulfilmentRecording): number {
  return r.events.at(-1)?.t ?? 0;
}

const seen = (r: FulfilmentRecording, now: number) => r.events.filter((e) => e.t <= now);

/** One step of one run, as it stood at `now`. */
export function cellAt(r: FulfilmentRecording, run: number, step: string, now: number): CellState {
  const mine = r.events.filter((e) => e.run === run && e.step === step);
  const noSteps = mine.find((e) => e.kind === "nosteps");
  if (noSteps) {
    // Restored on a resumed run: shown as kept once the run starts. The checkpoint itself records no step: it is done
    // once the step before it is.
    if (noSteps.state === "RESTORED") {
      const runStarted = r.events.some((e) => e.kind === "step" && e.run === run && e.t <= now);
      return runStarted ? "skipped" : "idle";
    }
    const index = COLUMNS.indexOf(step as (typeof COLUMNS)[number]);
    return index > 0 && cellAt(r, run, COLUMNS[index - 1], now) === "done" ? "done" : "idle";
  }
  const last = mine.filter((e) => e.kind === "step" && e.t <= now).at(-1);
  if (!last) return "idle";
  if (last.status === "running") return "running";
  return last.status === "completed" ? "done" : "interrupted";
}

/** Whether the worker is running at `now`: started, killed, started again. */
export function workerAt(r: FulfilmentRecording, now: number): "running" | "killed" {
  const last = seen(r, now)
    .filter((e) => e.kind === "worker")
    .at(-1);
  return last?.state === "killed" ? "killed" : "running";
}

/** How many labels have been bought by `now`, across both runs. */
export function labelsAt(r: FulfilmentRecording, now: number): number {
  return seen(r, now).filter((e) => e.kind === "step" && e.step === "BuyLabelJunction" && e.status === "completed").length;
}

/** The line under the controls: what the last thing that happened was. */
export function captionAt(r: FulfilmentRecording, now: number): string | null {
  const events = seen(r, now);
  for (let i = events.length - 1; i >= 0; i--) {
    const e = events[i];
    switch (e.kind) {
      case "completed":
        return r.labelsBought === 1 ? "Packed. One label was bought for the order, by the first run." : `Packed, with ${r.labelsBought} labels bought.`;
      case "answer":
        return e.success ? "The resume is queued, and the worker picks it up." : `The resume was refused: ${e.message}`;
      case "request":
        return "Staff press Resume on the failed run in the console.";
      case "resumable":
        return e.canResume ? "The failed run kept its label at the checkpoint, so it can resume after it." : "The run cannot resume.";
      case "failed":
        return `About a minute later the hub gives up on the run: ${e.reason ?? "it failed"}.`;
      case "worker":
        if (e.state === "killed") return "The worker process is killed while it packs, as a crash would end it.";
        if (events.some((x) => x.kind === "failed")) return "The worker is started again.";
        break;
      case "step":
        if (e.run === 2 && e.status === "running") return "The resumed run starts at Pack, with the label the first run kept.";
        if (e.run === 1 && e.step === "PackOrderJunction" && e.status === "running") return "The label is bought and kept. The worker starts packing.";
        if (e.run === 1 && e.status === "running") return "The worker picks up the order: it chooses a box and asks the courier for rates, side by side.";
        break;
      case "placed":
        return "The order is placed, and the hub queues its fulfilment for the worker.";
    }
  }
  return null;
}

/** The milliseconds the hub waited before it failed the run, which the replay leaves out, once that point is reached. */
export function waitCutAt(r: FulfilmentRecording, now: number): number {
  return seen(r, now).find((e) => e.kind === "failed")?.gap ?? 0;
}
