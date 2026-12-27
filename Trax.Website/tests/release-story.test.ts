// Checks the moving picture at the front of the deploy section (src/lib/release-story.ts) against the recordings it is
// read from: the shop's release in the test runner (release-recordings.json, made by ShopfrontRecordings' ReleaseTake)
// and the Hub + Workers Kubernetes runs, and that the simulated AWS picture can never pass for a recorded one.
// Run with `npm test`.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import data from "../src/data/deploy-recordings.json" with { type: "json" };
import shopData from "../src/data/release-recordings.json" with { type: "json" };
import { healthAt, type DeployRecordings } from "../src/lib/deploy-replay.ts";
import {
  DOTS_PER_SECOND,
  SIMULATED_CAPTION,
  STORY_MS,
  STORY_SOURCE,
  captionAt,
  counterAt,
  drainedAt,
  sourceLabel,
  stepAt,
  storyOf as storyOfAll,
  waitedFor,
  type ShopRecordings,
  type StoryKind,
  type StoryTarget,
} from "../src/lib/release-story.ts";

const recordings = data as unknown as DeployRecordings;
const shop = shopData as unknown as ShopRecordings;
const release = shop.release;
const storyOf = (rec: DeployRecordings, kind: StoryKind, target: StoryTarget) => storyOfAll(rec, shop, kind, target);
const at = (process: string, state: string) => release.processes.find((p) => p.name === process)?.events.find((e) => e.state === state)?.t ?? null;
const source = (key: "release-while-busy" | "broken-release") => {
  const s = recordings.shapes[STORY_SOURCE.shape].targets[STORY_SOURCE.target]?.scenarios[key];
  assert.ok(s, `no ${key} recorded for the story`);
  return s;
};

test("a normal release: the job finishes, then v2 starts, gets ready, and v1 goes, in that order", () => {
  const story = storyOf(recordings, "normal", "kubernetes");
  assert.ok(story && !story.simulated && story.source === "runner" && story.job && story.waiting);
  assert.ok(story.job.to <= story.v2.from, "v2 started before the job finished");
  assert.ok(story.waiting.from < story.job.to, "the release did not wait on the job");
  assert.ok(story.job.from < story.waiting.to, "the job started after the drain");
  assert.ok(story.v2.readyAt != null && story.v2.readyAt < (story.v1.goneAt ?? Infinity), "v1 went before v2 was ready");
  assert.ok(story.v1.goneAt != null && story.v1.goneAt <= STORY_MS);
  assert.ok(story.dots.some((d) => d.to === "v2") && story.dots.some((d) => d.to === "v1"));
});

test("the shop's job is a real order: started before the drain, finished by the old worker, nothing after it on the old one", () => {
  const drained = drainedAt(release);
  assert.ok(drained != null, "the drain never said it drained");
  const waited = waitedFor(release);
  assert.ok(waited.length > 0, "nothing was running when the drain started");
  for (const run of waited) {
    assert.equal(run.by, "worker v1", `run ${run.id} ran on ${run.by}`);
    assert.ok(run.ended != null && run.ended < (at("hub v2", "starting") ?? 0), `run ${run.id} was still going when v2 started`);
    assert.match(run.name, /FulfilOrder/);
  }
  const resumed = at("resume", "done");
  assert.ok(resumed != null);
  for (const run of release.runs.filter((r) => r.started > drained)) {
    assert.equal(run.by, "worker v2", `run ${run.id}, started during or after the drain, ran on ${run.by}`);
    assert.ok(run.started >= resumed, `run ${run.id} started before the drain ended`);
  }
  assert.ok(release.runs.some((r) => r.by === "worker v2" && r.ended != null), "the new worker packed nothing");
  // The drain's own report says it waited.
  assert.ok(release.cli.some((l) => l.from === "drain" && /still busy/.test(l.text)), "the drain never found anything busy");
  assert.ok(release.cli.some((l) => l.from === "drain" && /^Nothing is busy/.test(l.text)));
  assert.ok(release.cli.some((l) => l.from === "resume" && /^The deploy's drain is ended/.test(l.text)));
});

test("the shop's release takes trax deploy's steps in trax deploy's order", () => {
  const command = (re: RegExp) => release.cli.find((l) => l.from === "recorder" && re.test(l.text))?.t ?? -1;
  const order = [command(/--trax-migrate/), command(/--trax-drain 00:05:00/), at("hub v2", "starting") ?? -1, command(/--trax-resume/)];
  assert.ok(order.every((t) => t >= 0), `a step is missing: ${order}`);
  assert.deepEqual(order, [...order].sort((a, b) => a - b), `out of order: ${order}`);
  assert.ok((at("migrate", "done") ?? Infinity) <= order[1], "the drain started before the migration ended");
  assert.ok((at("drain", "done") ?? Infinity) <= order[2], "v2 started before the drain ended");
  assert.ok((at("hub v2", "ready") ?? Infinity) <= (at("hub v1", "stopping") ?? -1), "v1 was taken out before v2 was ready");
  const preStop = (at("hub v1", "gone") ?? 0) - (at("hub v1", "stopping") ?? 0);
  assert.ok(preStop >= release.preStopSeconds * 1000, `hub v1 went ${preStop} ms after it was taken out`);
});

// What the recorder and the page say about trax deploy, held to the code that does it.
const QUOTES: { file: string; line: number; text: string }[] = [
  { file: "Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesDeployer.cs", line: 108, text: "await MigrateAsync(environment, manifests, ct)" },
  { file: "Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesDeployer.cs", line: 110, text: "await DrainAsync(environment, env.DrainTimeoutValue(), manifests, ct)" },
  { file: "Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesDeployer.cs", line: 113, text: "await RollAsync(file, manifests, before, drained, tag, afterDrain, ct)" },
  { file: "Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesDeployer.cs", line: 167, text: "var resumed = await ResumeAsync(manifests, ct)" },
  { file: "Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesTarget.cs", line: 47, text: "public const int PreStopSeconds = 10;" },
  { file: "Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesTarget.cs", line: 1277, text: "new V1RollingUpdateDeployment { MaxSurge = 1, MaxUnavailable = 0 }" },
  { file: "Trax.Effect/src/Trax.Effect/Configuration/Deploy/TraxMigrate.cs", line: 23, text: 'public const string Argument = "--trax-migrate";' },
  { file: "Trax.Effect/src/Trax.Effect/Configuration/Deploy/TraxDrain.cs", line: 38, text: 'public const string Argument = "--trax-drain";' },
  { file: "Trax.Effect/src/Trax.Effect/Configuration/Deploy/TraxDrain.cs", line: 41, text: 'public const string ResumeArgument = "--trax-resume";' },
  { file: "Trax.Samples/book/Shopfront/trax.deploy.json", line: 34, text: '"drainTimeout": "00:05:00",' },
];

test("the quoted sources say what the recorder does, at the lines quoted", () => {
  for (const q of QUOTES) {
    const lines = readFileSync(new URL(`../../${q.file}`, import.meta.url), "utf8").split("\n");
    assert.ok(lines[q.line - 1]?.includes(q.text), `${q.file}:${q.line} no longer reads ${q.text}`);
  }
  assert.equal(release.drainTimeout, "00:05:00");
  assert.equal(release.preStopSeconds, 10);
  const take = readFileSync(new URL("../../Trax.Samples/book/ShopfrontRecordings/tests/ShopfrontRecordings.Tests/ReleaseTake.cs", import.meta.url), "utf8");
  assert.match(take, /public const string DrainTimeout = "00:05:00";/);
  assert.match(take, /public const int PreStopSeconds = 10;/);
});

test("the page no longer says the job was staged, and says what the recording is", () => {
  const page = readFileSync(new URL("../src/components/landing/ReleaseStory.tsx", import.meta.url), "utf8");
  assert.doesNotMatch(page, /marked as running|ended by hand/);
  assert.match(page, /not a recorded trax deploy/);
  assert.match(page, /Both versions are the same build/);
});

test("the counter at the end of the picture is the recording's own count, with nothing failed", () => {
  const broken = storyOf(recordings, "broken", "kubernetes");
  assert.ok(broken);
  const s = source("broken-release");
  const h = healthAt(s, s.duration);
  assert.deepEqual(counterAt(broken, STORY_MS), { answered: h.answered, failed: h.failed });
  const normal = storyOf(recordings, "normal", "kubernetes");
  assert.ok(normal);
  const answered = release.probes.filter(([, ok]) => ok === 1).length;
  assert.deepEqual(counterAt(normal, STORY_MS), { answered, failed: release.probes.length - answered });
  for (const story of [normal, broken]) {
    assert.equal(counterAt(story, STORY_MS)?.failed, 0, `${story.kind}: a request failed, so the picture's "failed 0" is wrong`);
    // And it only ever counts up.
    let last = 0;
    for (let t = 0; t <= STORY_MS; t += 250) {
      const c = counterAt(story, t);
      assert.ok(c && c.answered >= last);
      last = c.answered;
    }
  }
});

test("a broken release: v2 never gets ready, requests stay on v1, and v2 is taken away", () => {
  const story = storyOf(recordings, "broken", "kubernetes");
  assert.ok(story);
  assert.equal(story.v2.readyAt, null);
  assert.ok(story.v2.crashes.length > 0 && story.v2.goneAt != null);
  assert.ok(story.dots.every((d) => d.to === "v1" && d.ok));
  assert.equal(story.v1.goneAt, null, "v1 stopped in the broken release");
  assert.match(captionAt(story, STORY_MS), /back on its own/);
  assert.ok(source("broken-release").cli.some((l) => /rolled back to the version it ran before this deploy/.test(l.text)));
});

test("the closing captions claim nothing failed only when the recording failed no request", () => {
  const claims = /No request failed|never stopped answering/;
  for (const kind of ["normal", "broken"] as const) {
    const clean = storyOf(recordings, kind, "kubernetes");
    assert.ok(clean);
    assert.match(clean.captions.map((c) => c.text).join(" "), claims, `${kind}: the clean recording lost its claim`);
  }
  assert.doesNotMatch(storyOf(recordings, "broken", "aws")?.captions.map((c) => c.text).join(" ") ?? "", claims, "the simulated picture claims what nothing measured");

  const dropped = structuredClone(recordings);
  const s = dropped.shapes[STORY_SOURCE.shape].targets[STORY_SOURCE.target]?.scenarios["broken-release"];
  assert.ok(s);
  s.probes[Math.floor(s.probes.length / 2)][1] = 0;
  s.probes[Math.floor(s.probes.length / 3)][1] = 0;
  const shopDropped = structuredClone(shop);
  shopDropped.release.probes[Math.floor(shopDropped.release.probes.length / 2)][1] = 0;
  shopDropped.release.probes[Math.floor(shopDropped.release.probes.length / 3)][1] = 0;
  for (const kind of ["normal", "broken"] as const) {
    const story = storyOfAll(dropped, shopDropped, kind, "kubernetes");
    assert.ok(story);
    const text = story.captions.map((c) => c.text).join(" ");
    assert.doesNotMatch(text, claims, `${kind}: ${text}`);
    assert.match(text, /2 requests failed/, `${kind}: ${text}`);
  }
});

test("AWS is simulated: marked in the data, never counted, never in the recorded shapes", () => {
  const sim = recordings.simulated?.aws;
  assert.ok(sim && sim.simulated === true && sim.reason.length > 0 && sim.basis.length >= 3);
  for (const b of sim.basis) assert.ok(readFileSync(new URL(`../../${b.source.split(" ")[0]}`, import.meta.url), "utf8").length > 0, b.source);
  for (const shape of Object.values(recordings.shapes)) assert.ok(!("aws" in shape.targets), "a simulated target sits among the recorded ones");
  // The shop's release has no simulated picture: it was recorded once, in the test runner.
  assert.equal(storyOf(recordings, "normal", "aws")?.simulated, false);
  for (const kind of ["broken"] as const) {
    const story = storyOf(recordings, kind, "aws");
    assert.ok(story && story.simulated);
    assert.equal(story.probes.length, 0);
    assert.equal(story.dots.length, 0, "the simulated picture draws recorded requests");
    for (let at = 0; at <= STORY_MS; at += 1000) assert.equal(counterAt(story, at), null, "the simulated picture counts requests");
  }
});

test("the page labels AWS simulated whenever it shows it", () => {
  assert.equal(SIMULATED_CAPTION, "Simulated from what the deploy does on ECS; not yet recorded on AWS.");
  const page = readFileSync(new URL("../src/components/landing/ReleaseStory.tsx", import.meta.url), "utf8");
  assert.match(page, /story\.simulated && \(/, "no badge on the simulated picture");
  assert.match(page, /\{SIMULATED_CAPTION\}/, "the caption is not shown");
});

test("the picture's copy keeps to the home page's rules", () => {
  for (const file of ["src/components/landing/ReleaseStory.tsx", "src/lib/release-story.ts", "src/components/landing/ShipIt.tsx"]) {
    const text = readFileSync(new URL(`../${file}`, import.meta.url), "utf8");
    const prose = [...text.matchAll(/"([^"\n]{12,})"|>([^<>{}\n]{12,})</g)].map((m) => m[1] ?? m[2]).join("\n");
    assert.ok(!prose.includes("—"), `${file} has an em dash`);
    assert.ok(!/\b(trains?|junctions?|TypeScript)\b/i.test(prose), `${file}: ${prose.match(/.*\b(trains?|junctions?|TypeScript)\b.*/i)?.[0]}`);
  }
});

test("each dot is a recorded request, sampled sparsely enough to follow", () => {
  for (const kind of ["normal", "broken"] as const) {
    const story = storyOf(recordings, kind, "kubernetes");
    assert.ok(story);
    const probes = kind === "normal" ? release.probes : source("broken-release").probes;
    // Every perDot-th recorded request, in order, at the story time of its own recorded moment.
    const sampled = probes.filter((_, i) => i % story.perDot === 0);
    assert.equal(story.dots.length, sampled.length, kind);
    story.dots.forEach((d, i) => {
      assert.equal(d.ok, sampled[i][1] === 1);
      assert.ok(Math.abs(story.recordedAt(d.at) - sampled[i][0]) < 2, `${kind}: dot ${i} is not at its request's time`);
    });
    const perSecond = story.dots.length / (STORY_MS / 1000);
    assert.ok(perSecond <= DOTS_PER_SECOND * 1.5 && perSecond >= DOTS_PER_SECOND / 2, `${kind}: ${perSecond.toFixed(1)} dots a second`);
    // A handful on screen at once: a dot is drawn for three seconds.
    let most = 0;
    for (let at = 0; at <= STORY_MS; at += 100) most = Math.max(most, story.dots.filter((d) => Math.abs(d.at - at) <= 1500).length);
    assert.ok(most <= 8, `${kind}: ${most} dots on screen at once`);
  }
});

test("the deploy's steps light in the order the recording shows them", () => {
  const cases: [StoryKind, StoryTarget, string[]][] = [
    ["normal", "kubernetes", ["migrate", "drain", "start", "move", "stop", "resume"]],
    ["broken", "kubernetes", ["build", "migrate", "drain", "start", "never", "back", "resume"]],
    ["broken", "aws", ["build", "migrate", "drain", "start", "never", "back", "resume"]],
  ];
  for (const [kind, target, expect] of cases) {
    const story = storyOf(recordings, kind, target);
    assert.ok(story);
    assert.deepEqual(story.steps.map((s) => s.key), expect, `${kind} on ${target}`);
    const recorded = story.steps.map((s) => s.recorded);
    assert.deepEqual(recorded, [...recorded].sort((a, b) => a - b), `${kind} on ${target}: a step starts before the one before it`);
    assert.ok(story.steps.every((s, i) => i === 0 || s.at >= story.steps[i - 1].at));
    assert.equal(stepAt(story, STORY_MS), story.steps.length - 1);
    for (const s of story.steps) assert.ok(s.label.split(" ").length <= 3 && s.line.length < 80, s.label);
  }
  // The recorder's own commands are where the shop's steps start, and the CLI's lines where the broken release's do.
  const normal = storyOf(recordings, "normal", "kubernetes");
  const t = (re: RegExp) => release.cli.find((l) => l.from === "recorder" && re.test(l.text))?.t;
  assert.equal(normal?.steps.find((x) => x.key === "migrate")?.recorded, t(/--trax-migrate/));
  assert.equal(normal?.steps.find((x) => x.key === "drain")?.recorded, t(/--trax-drain/));
  assert.equal(normal?.steps.find((x) => x.key === "resume")?.recorded, t(/--trax-resume/));
  const s = source("broken-release");
  const broken = storyOf(recordings, "broken", "kubernetes");
  const cli = (re: RegExp) => s.cli.find((l) => re.test(l.text))?.t;
  assert.equal(broken?.steps.find((x) => x.key === "migrate")?.recorded, cli(/^Migrating the database/));
  assert.equal(broken?.steps.find((x) => x.key === "back")?.recorded, cli(/^Rolling the services back/));
});

test("the picture names where it ran: the shop in the test runner, trax deploy on Kubernetes, or on AWS, simulated", () => {
  const shopStory = storyOf(recordings, "normal", "kubernetes");
  const k8s = storyOf(recordings, "broken", "kubernetes");
  const aws = storyOf(recordings, "broken", "aws");
  assert.ok(shopStory && k8s && aws);
  assert.equal(sourceLabel(shopStory), "the shop's hub and worker, two versions, recorded in the test runner");
  assert.equal(sourceLabel(k8s), "trax deploy on Kubernetes (k3s), recorded");
  assert.equal(sourceLabel(aws), "trax deploy on AWS (ECS), simulated");
  assert.doesNotMatch(shopStory.terminal.title, /trax deploy/, "the shop's terminal claims trax deploy ran");
});
