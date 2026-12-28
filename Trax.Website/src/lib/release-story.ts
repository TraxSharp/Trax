// The moving picture at the front of the home page's deploy section (ReleaseStory.tsx): one release told in about
// twenty seconds. Everything in it is read off a recorded run: the order things happened in, when each copy of the hub
// started, got ready and stopped, the job the release waited for, and every request with its answer. Only the clock
// is compressed: long quiet stretches are shortened more than short busy ones, and nothing changes order.
//
// The normal release is the shop's, recorded in the trax-test runner by Trax.Samples/book/ShopfrontRecordings
// (ReleaseTake.cs) into src/data/release-recordings.json. The runner has no cluster, so it is not a recorded
// trax deploy: the shop's hub and worker run as processes, and the recorder takes trax deploy's Kubernetes steps in
// its order. The job it waits for is a real order being packed by the old worker.
//
// The broken release is the recorded Kubernetes run of the DistributedWorkers sample's hub, in
// src/data/deploy-recordings.json. AWS has not been recorded (there is no account yet). Its picture of the broken
// release is simulated: the same story, timed like the Kubernetes recording, with the steps the ECS deploy takes in
// the code (see `simulated` in the recordings). It has no requests and no counts, so nothing it shows can be mistaken
// for, or added to, a measured number.
import { lanesOf, type DeployRecordings, type DeployScenario, type RecordedProcess } from "./deploy-replay.ts";

export const STORY_MS = 24000;

/** About how many recorded requests are drawn per second of the picture: few enough to follow each one. */
export const DOTS_PER_SECOND = 1.2;

/** The shape and target the broken release is recorded from. */
export const STORY_SOURCE = { shape: "hub-workers", target: "kubernetes" } as const;

/** What the page says whenever the AWS picture is showing. */
export const SIMULATED_CAPTION = "Simulated from what the deploy does on ECS; not yet recorded on AWS.";

export type StoryKind = "normal" | "broken";
export type StoryTarget = "kubernetes" | "aws";
/** Where a story's picture comes from: a recorded trax deploy on k3s, the shop in the test runner, or simulated. */
export type StorySource = "kubernetes" | "runner" | "aws";

export interface SimulatedTarget {
  simulated: true;
  reason: string;
  modelledOn: { shape: string; target: string };
  /** What the ECS deploy does, with where in the code it does it. */
  basis: { step: string; source: string }[];
}

/** One fulfilment of an order in the shop's release, as trax.metadata had it, on the recording's clock. */
export interface ShopRun {
  id: number;
  name: string;
  started: number;
  ended: number | null;
  state: string;
  /** The process that ran it, found by its host_instance_id: "worker v1" or "worker v2". */
  by: string | null;
}

/** A line of the shop's release: a command the recorder ran, or what a step printed. */
export interface ShopLine {
  t: number;
  /** recorder: a command it ran. migrate, drain, resume: that step's own report. */
  from: "recorder" | "migrate" | "drain" | "resume";
  text: string;
}

/** The shop's release, as ReleaseTake.cs wrote it. */
export interface ShopRelease {
  duration: number;
  probe: string;
  drainTimeout: string;
  preStopSeconds: number;
  orders: number;
  cli: ShopLine[];
  processes: RecordedProcess[];
  probes: [number, number][];
  runs: ShopRun[];
}

export interface ShopRecordings {
  recorder: string;
  release: ShopRelease;
}

/** What a story reads off its recording, whichever one it is. */
interface Recorded {
  duration: number;
  probe: string;
  processes: RecordedProcess[];
  probes: [number, number][];
  /** The lines the terminal shows. */
  lines: { t: number; text: string }[];
  /** The job the release waited for, if any. */
  job: { from: number; to: number } | null;
  /** When each step started, as its own line or the recorder's command shows it. */
  marks: { built: number | null; migrated: number | null; drained: number | null; rolledBack: number | null; resumed: number | null };
}

export interface StoryDot {
  /** Story time the request reached a version. */
  at: number;
  to: "v1" | "v2";
  ok: boolean;
}

/** One step of the deploy, lit from the moment the recording shows it start. */
export interface StoryStep {
  key: string;
  label: string;
  /** A short line under the step while it is the current one. */
  line: string;
  /** Story time it starts. */
  at: number;
  /** Recorded time it starts, from the CLI's line or the pod that shows it. */
  recorded: number;
}

export interface Story {
  kind: StoryKind;
  source: StorySource;
  simulated: boolean;
  /** The busy job: story times it ran from and to, or null when this release had none. */
  job: { from: number; to: number } | null;
  /** The release waiting on the job (the drain), in story time. */
  waiting: { from: number; to: number } | null;
  v1: { readyUntil: number; goneAt: number | null };
  v2: { from: number; readyAt: number | null; crashes: number[]; goneAt: number | null };
  /** A sample of the recorded requests, drawn as dots; empty when simulated. */
  dots: StoryDot[];
  /** One dot stands for this many recorded requests. */
  perDot: number;
  captions: { at: number; text: string }[];
  steps: StoryStep[];
  /** Maps story time back to recorded time, for the counter. */
  recordedAt: (storyMs: number) => number;
  /** How long the recorded run took, in milliseconds. */
  duration: number;
  /** The recorded requests, [t, 1 answered | 0 failed]; empty when simulated. */
  probes: [number, number][];
  /** What the terminal shows: its title, and each line at its recorded time. Empty when simulated. */
  terminal: { title: string; lines: { t: number; text: string }[] };
}

/** A piecewise-linear clock from recorded time to story time through the moments given, kept in order. */
function compress(keys: number[], duration: number): { to: (t: number) => number; from: (s: number) => number } {
  const k = [...new Set([0, ...keys.filter((t) => t > 0 && t < duration), duration])].sort((a, b) => a - b);
  // Each stretch gets story time by the square root of its length: a long wait still reads as the longest, but
  // does not swallow the picture.
  const weights = k.slice(1).map((t, i) => Math.sqrt(t - k[i]));
  const total = weights.reduce((a, b) => a + b, 0) || 1;
  const s = [0];
  weights.forEach((w) => s.push(s[s.length - 1] + (w / total) * STORY_MS));
  const map = (xs: number[], ys: number[], x: number) => {
    if (x <= xs[0]) return ys[0];
    for (let i = 1; i < xs.length; i++)
      if (x <= xs[i]) return ys[i - 1] + ((x - xs[i - 1]) / Math.max(1, xs[i] - xs[i - 1])) * (ys[i] - ys[i - 1]);
    return ys[ys.length - 1];
  };
  return { to: (t) => map(k, s, t), from: (x) => map(s, k, x) };
}

const firstAt = (p: RecordedProcess | undefined, states: string[]) => p?.events.find((e) => states.includes(e.state))?.t ?? null;

/** The hub copies of a recorded run: the one serving when it began, and the new one. */
function hubsOf(s: { processes: RecordedProcess[]; probe: string }) {
  const lane = lanesOf(s as DeployScenario).find((l) => l.key === s.probe);
  const bars = lane?.rows.flat() ?? [];
  const old = bars.find((b) => b.version === "old")?.process ?? bars[0]?.process;
  const fresh = bars.find((b) => b.version === "new")?.process;
  return { old, fresh };
}

function recordedScenario(rec: DeployRecordings, kind: StoryKind): DeployScenario | null {
  const t = rec.shapes[STORY_SOURCE.shape]?.targets[STORY_SOURCE.target];
  return t?.scenarios[kind === "normal" ? "release-while-busy" : "broken-release"] ?? null;
}

/** A recorded trax deploy on Kubernetes, read for the story. */
function fromDeploy(s: DeployScenario): Recorded {
  const line = (re: RegExp) => s.cli.find((l) => l.from === "trax" && re.test(l.text))?.t ?? null;
  return {
    duration: s.duration,
    probe: s.probe,
    processes: s.processes,
    probes: s.probes,
    lines: s.cli.filter((l) => l.from === "trax"),
    job: s.run ? { from: 0, to: s.run.ended } : null,
    marks: {
      built: line(/^(Asking|Building|Pushing)/),
      migrated: line(/^Migrating the database/),
      drained: line(/^Draining:/),
      rolledBack: line(/^Rolling the services back/),
      resumed: line(/^Ending the drain/),
    },
  };
}

/** When the shop's drain said it had stopped new work: the moment the release starts waiting. */
export function drainedAt(r: ShopRelease): number | null {
  return r.cli.find((l) => l.from === "drain" && l.text.startsWith("Drained:"))?.t ?? null;
}

/**
 * The fulfilments the shop's drain found busy: started before it stopped new work and not yet finished. The one that
 * finished last is the job the release waited for.
 */
export function waitedFor(r: ShopRelease): ShopRun[] {
  const drained = drainedAt(r);
  if (drained == null) return [];
  return r.runs.filter((run) => run.started < drained && (run.ended ?? Infinity) > drained);
}

/** The shop's release in the test runner, read for the story. */
function fromShop(r: ShopRelease): Recorded {
  const command = (re: RegExp) => r.cli.find((l) => l.from === "recorder" && re.test(l.text))?.t ?? null;
  const waited = waitedFor(r);
  const last = waited.reduce<ShopRun | null>((a, b) => (a == null || (b.ended ?? Infinity) > (a.ended ?? Infinity) ? b : a), null);
  return {
    duration: r.duration,
    probe: r.probe,
    processes: r.processes,
    probes: r.probes,
    lines: r.cli.map((l) => ({ t: l.t, text: l.text })),
    job: last && last.ended != null ? { from: last.started, to: last.ended } : null,
    marks: {
      built: null,
      migrated: command(/--trax-migrate/),
      drained: command(/--trax-drain/),
      rolledBack: null,
      resumed: command(/--trax-resume/),
    },
  };
}

/**
 * The story of one release. The normal release is the shop's, recorded in the test runner, and has no AWS picture;
 * the broken one is the Kubernetes recording, compressed, or on AWS (simulated) that recording's timing and nothing
 * else: no requests, no counts.
 */
export function storyOf(rec: DeployRecordings, shop: ShopRecordings | null, kind: StoryKind, target: StoryTarget): Story | null {
  if (kind === "normal") return shop ? build(fromShop(shop.release), kind, "runner") : null;
  const s = recordedScenario(rec, kind);
  if (!s) return null;
  if (target === "aws" && rec.simulated?.aws?.simulated !== true) return null;
  return build(fromDeploy(s), kind, target);
}

function build(s: Recorded, kind: StoryKind, source: StorySource): Story | null {
  const simulated = source === "aws";
  const runner = source === "runner";
  const { old, fresh } = hubsOf(s);
  if (!old || !fresh) return null;

  const drainJob = s.processes.find((p) => p.service === "drain");
  const drainFrom = firstAt(drainJob, ["starting", "running"]);
  const drainTo = firstAt(drainJob, ["done", "failed"]);
  const jobFrom = s.job?.from ?? null;
  const jobTo = s.job?.to ?? null;
  const v2From = fresh.events[0].t;
  const v2Ready = firstAt(fresh, ["ready"]);
  const v2Gone = firstAt(fresh, ["stopping", "gone"]);
  const crashes = fresh.events.filter((e) => e.state === "crashing").map((e) => e.t);
  const v1Stop = firstAt(old, ["stopping"]);
  const v1Gone = firstAt(old, ["gone"]);
  const { built, migrated, drained, rolledBack, resumed } = s.marks;

  const keys = [jobFrom, drainFrom, drainTo, jobTo, v2From, v2Ready, v1Stop, v1Gone, v2Gone, crashes[0], migrated, drained, rolledBack, resumed].filter(
    (t): t is number => t != null,
  );
  const clock = compress(keys, s.duration);
  const at = (t: number | null) => (t == null ? null : clock.to(t));

  // A sample of the recorded requests: about DOTS_PER_SECOND a second of story time, each going to a copy that was ready when
  // it was sent, taking turns when two were.
  const perDot = simulated ? 0 : Math.max(1, Math.round(s.probes.length / ((STORY_MS / 1000) * DOTS_PER_SECOND)));
  const dots: StoryDot[] = [];
  if (!simulated)
    s.probes.forEach(([t, ok], i) => {
      if (i % perDot !== 0) return;
      const v1Ready = t < (v1Stop ?? Infinity);
      const v2IsReady = v2Ready != null && t >= v2Ready && t < (v2Gone ?? Infinity);
      const to = v1Ready && v2IsReady ? (dots.length % 2 ? "v2" : "v1") : v2IsReady ? "v2" : "v1";
      dots.push({ at: clock.to(t), to, ok: ok === 1 });
    });

  // The closing claims only stand when no recorded request failed. A simulated picture measured nothing, so it makes
  // none.
  const failed = s.probes.filter(([, ok]) => ok !== 1).length;
  const clean = runner ? " No request failed." : kind === "normal" ? " Nobody had to wait." : " It never stopped answering.";
  const outcome = simulated ? "" : failed === 0 ? clean : ` ${failed} requests failed.`;
  const captions: { at: number; text: string }[] = runner
    ? [
        { at: 0, text: "People are using the shop: browsing, ordering, and the worker packing orders." },
        ...(drainFrom != null ? [{ at: clock.to(drainFrom), text: "A new version is ready to go. No new work starts, and the release waits for the packing under way." }] : []),
        ...(jobTo != null ? [{ at: clock.to(jobTo), text: "The old worker finishes packing the order." }] : []),
        ...(drainTo != null ? [{ at: clock.to(drainTo), text: "Nothing is busy any more, so the release goes ahead." }] : []),
        { at: clock.to(v2From), text: "The new version starts beside the old one. Requests still go to the old one." },
        ...(v2Ready != null ? [{ at: clock.to(v2Ready), text: "The new version is ready, so requests move over to it." }] : []),
        ...(resumed != null ? [{ at: clock.to(resumed), text: "The drain ends, and the new worker packs the orders that waited." }] : []),
        ...(v1Gone != null ? [{ at: clock.to(v1Gone), text: `The old version is gone.${outcome}` }] : []),
      ].sort((a, b) => a.at - b.at)
    : kind === "normal"
      ? [
          { at: 0, text: "People are using the app." },
          { at: clock.to(v2From), text: "The new version starts beside the old one. Requests still go to the old one." },
          ...(v2Ready != null ? [{ at: clock.to(v2Ready), text: "The new version is ready, so requests move over to it." }] : []),
          ...(v1Gone != null ? [{ at: clock.to(v1Gone), text: `The old version is gone.${outcome}` }] : []),
        ]
      : [
          { at: 0, text: "People are using the app." },
          { at: clock.to(v2From), text: "A new version starts beside the old one, but it fails as it starts." },
          ...(crashes[0] != null ? [{ at: clock.to(crashes[0]), text: "It never gets ready, so requests stay on the old version." }] : []),
          ...(v2Gone != null ? [{ at: clock.to(v2Gone), text: `The deploy puts the old version back on its own.${outcome}` }] : []),
        ];

  const aws = source === "aws";
  const step = (key: string, label: string, line: string, t: number | null): StoryStep[] =>
    t == null ? [] : [{ key, label, line, at: clock.to(t), recorded: t }];
  const steps: StoryStep[] = [
    ...(runner ? [] : step("build", "Build", aws ? "Builds the images and pushes them to ECR." : "Builds the images and pushes them to the registry.", built ?? 0)),
    ...step(
      "migrate",
      "Migrate",
      aws ? "Runs the migration as an ECS task." : runner ? "Runs the new hub once with --trax-migrate." : "Runs the migration as a Kubernetes Job.",
      migrated,
    ),
    ...step(
      "drain",
      "Drain",
      aws ? "A drain task waits for the work still running." : runner ? "The new hub, run with --trax-drain, waits for the work still running." : "A drain Job waits for the work still running.",
      drained,
    ),
    ...step("start", "Start v2", aws ? "The rolling update starts a new task beside the old one." : runner ? "The new hub and worker start beside the old ones." : "The new pod starts beside the old one.", v2From),
    ...(kind === "normal"
      ? [
          ...step("move", "Move requests", runner ? "Requests go to the new hub once it is live." : "The Service sends requests to the ready new pod.", v2Ready),
          ...step("stop", "Stop v1", runner ? "The old hub is taken out, then sent SIGTERM." : "The old pod stops.", v1Stop),
        ]
      : [
          ...step("never", "Never ready", aws ? "The new task never passes its health check." : "The new pod never passes its readiness check.", crashes[0] ?? null),
          ...step("back", "Put v1 back", aws ? "The circuit breaker rolls the service back." : "The deploy puts every service back as it was.", rolledBack ?? v2Gone),
        ]),
    ...step("resume", "Resume", aws ? "A task ends the drain." : runner ? "The new hub, run with --trax-resume, ends the drain." : "A Job ends the drain.", resumed),
  ];

  return {
    kind,
    source,
    simulated,
    steps,
    job: jobFrom != null && jobTo != null ? { from: clock.to(jobFrom), to: clock.to(jobTo) } : null,
    waiting: drainFrom != null && drainTo != null ? { from: clock.to(drainFrom), to: clock.to(drainTo) } : null,
    v1: { readyUntil: at(v1Stop) ?? STORY_MS, goneAt: at(v1Gone) },
    v2: { from: clock.to(v2From), readyAt: at(v2Ready), crashes: crashes.map((t) => clock.to(t)), goneAt: at(v2Gone) },
    dots,
    perDot,
    captions,
    recordedAt: clock.from,
    duration: s.duration,
    probes: simulated ? [] : s.probes,
    terminal: simulated
      ? { title: "$ trax deploy --env cluster", lines: [] }
      : runner
        ? { title: "what the recorder ran, and what each step printed", lines: s.lines }
        : { title: "$ trax deploy --env cluster", lines: s.lines },
  };
}

/** The caption at a story time. */
export function captionAt(story: Story, at: number): string {
  let text = story.captions[0]?.text ?? "";
  for (const c of story.captions) if (c.at <= at) text = c.text;
  return text;
}

/**
 * The counter at a story time: every recorded request up to the matching recorded moment, answered and failed. Null
 * for a simulated story, which measured nothing.
 */
export function counterAt(story: Story, at: number): { answered: number; failed: number } | null {
  if (story.simulated) return null;
  const until = story.recordedAt(at);
  let answered = 0;
  let failed = 0;
  for (const [t, ok] of story.probes) {
    if (t > until) break;
    if (ok) answered++;
    else failed++;
  }
  return { answered, failed };
}

/** What each box is called on each target. */
export const LABELS: Record<StorySource, { copy: string; router: string; job: string; wait: string }> = {
  kubernetes: { copy: "a pod", router: "the Service", job: "a running job", wait: "the drain Job waits" },
  runner: { copy: "a process", router: "the recorder", job: "packing an order", wait: "the drain waits" },
  aws: { copy: "an ECS task", router: "the load balancer", job: "a running job", wait: "the drain task waits" },
};

/** The step under way at a story time: the last one started, or -1 before the first. */
export function stepAt(story: Story, at: number): number {
  let current = -1;
  story.steps.forEach((step, i) => {
    if (step.at <= at) current = i;
  });
  return current;
}

/** What the picture is of, named for the target. */
export function sourceLabel(story: Story): string {
  if (story.source === "runner") return "the shop's hub and worker, two versions, recorded in the test runner";
  return story.simulated ? "trax deploy on AWS (ECS), simulated" : "trax deploy on Kubernetes (k3s), recorded";
}

/** The story time of a recorded moment: the clock run backwards, found by halving, since it only ever moves forward. */
export function storyTimeOf(story: Story, recorded: number): number {
  let lo = 0;
  let hi = STORY_MS;
  for (let i = 0; i < 40; i++) {
    const mid = (lo + hi) / 2;
    if (story.recordedAt(mid) < recorded) lo = mid;
    else hi = mid;
  }
  return hi;
}

/**
 * The requests as stretches of story time, each marked by whether any recorded request in it failed. Empty for a
 * simulated story, which measured nothing.
 */
export function healthOf(story: Story, stretches = 120): { from: number; to: number; failed: boolean }[] {
  if (story.simulated) return [];
  const out: { from: number; to: number; failed: boolean }[] = [];
  let before = counterAt(story, 0)?.failed ?? 0;
  for (let i = 0; i < stretches; i++) {
    const from = (i / stretches) * STORY_MS;
    const to = ((i + 1) / stretches) * STORY_MS;
    const now = counterAt(story, to)?.failed ?? 0;
    out.push({ from, to, failed: now > before });
    before = now;
  }
  return out;
}
