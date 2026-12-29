import { act, renderHook } from "@testing-library/react";
import type { ReactNode } from "react";
import { expect, test } from "vitest";
import { ConsoleClient, ConsoleClientProvider, useTraxQuery, useTraxSubscription } from "./consoleClient";
import { isActive } from "./activity";
import type { TraxAnswer, TraxDocument, TraxRequest, TraxSink, TraxTransport } from "../trax/index.g";

// The client's own rules over a transport the test answers by hand: which answer an entry keeps, when a read joins
// one in flight, what a network-only read shows, and when a shared stream opens and stops.

interface Pending {
  request: TraxRequest;
  resolve: (answer: TraxAnswer) => void;
  reject: (error: unknown) => void;
}

interface Opened {
  request: TraxRequest;
  sink: TraxSink<TraxAnswer>;
  stopped: boolean;
}

function fakeTransport() {
  const pending: Pending[] = [];
  const streams: Opened[] = [];
  const transport: TraxTransport = {
    execute: (request) =>
      new Promise<TraxAnswer>((resolve, reject) => {
        pending.push({ request, resolve, reject });
      }),
    subscribe: (request, sink) => {
      const opened: Opened = { request, sink, stopped: false };
      streams.push(opened);
      return () => {
        opened.stopped = true;
      };
    },
  };
  return { transport, pending, streams };
}

const query = { name: "Thing", kind: "query", id: null, text: "" } as TraxDocument<{ id?: string; n?: number }, { v: number }>;
const feed = { name: "OnThing", kind: "subscription", id: null, text: "" } as TraxDocument<{ id?: string }, { v: string }>;

const flush = () => act(async () => {
  await new Promise((r) => setTimeout(r, 0));
});

function wrapper(client: ConsoleClient) {
  return ({ children }: { children?: ReactNode }) => <ConsoleClientProvider client={client}>{children}</ConsoleClientProvider>;
}

test("an older answer that arrives after a newer one is dropped", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const first = client.query(query, { id: "a" });
  const second = client.query(query, { id: "a" });
  expect(t.pending).toHaveLength(2);
  t.pending[1].resolve({ data: { v: 2 } });
  await second;
  t.pending[0].resolve({ data: { v: 1 } });
  await first;
  expect(client.entry("Thing:{\"id\":\"a\"}").snapshot.data).toEqual({ v: 2 });
});

test("a read joins one in flight; a fresh read sends its own", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const entry = client.entry("Thing:{}");
  const a = client.read(entry, query as TraxDocument<unknown, unknown>, undefined, {}, false);
  const b = client.read(entry, query as TraxDocument<unknown, unknown>, undefined, {}, false);
  expect(b).toBe(a);
  expect(t.pending).toHaveLength(1);
  void client.read(entry, query as TraxDocument<unknown, unknown>, undefined, {}, true);
  expect(t.pending).toHaveLength(2);
});

test("variables in another key order, or with an undefined value, are the same entry", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  void client.query(query, { n: 1, id: "a" });
  t.pending[0].resolve({ data: { v: 1 } });
  await flush();
  const hook = renderHook(() => useTraxQuery(query, { variables: { id: "a", n: 1, extra: undefined } as { id: string; n: number } }), {
    wrapper: wrapper(client),
  });
  expect(hook.result.current[0].data).toEqual({ v: 1 });
});

test("an error keeps the data the entry had; a failed transport is an error, not a throw", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  void client.query(query);
  t.pending[0].resolve({ data: { v: 1 } });
  await flush();
  const failed = client.query(query);
  t.pending[1].reject(new Error("socket closed"));
  const result = await failed;
  expect(result.error?.message).toBe("socket closed");
  const snapshot = client.entry("Thing:{}").snapshot;
  expect(snapshot.data).toEqual({ v: 1 });
  expect(snapshot.error?.message).toBe("socket closed");
});

test("the in-flight count goes up per request and back down when each answers", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  void client.query(query, { id: "a" });
  void client.mutation(query, { id: "b" });
  expect(isActive()).toBe(true);
  t.pending[0].resolve({ data: { v: 1 } });
  await flush();
  expect(isActive()).toBe(true);
  t.pending[1].reject(new Error("no"));
  await flush();
  expect(isActive()).toBe(false);
});

test("a network-only read shows nothing the cache held, only its own answer", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  void client.query(query, { id: "a" });
  t.pending[0].resolve({ data: { v: 1 } });
  await flush();

  const cached = renderHook(() => useTraxQuery(query, { variables: { id: "a" } }), { wrapper: wrapper(client) });
  expect(cached.result.current[0].data).toEqual({ v: 1 });
  expect(cached.result.current[0].stale).toBe(true);

  const fresh = renderHook(() => useTraxQuery(query, { variables: { id: "a" }, requestPolicy: "network-only" }), {
    wrapper: wrapper(client),
  });
  expect(fresh.result.current[0].data).toBeUndefined();
  expect(fresh.result.current[0].fetching).toBe(true);
  t.pending.at(-1)!.resolve({ data: { v: 2 } });
  await flush();
  expect(fresh.result.current[0].data).toEqual({ v: 2 });
});

test("two followers of one document and variables share one stream, which stops when the last leaves", () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const seen: string[] = [];
  const leaveA = client.subscribe(feed, { id: "x" }, (d) => seen.push(`a:${d.v}`), () => {});
  const leaveB = client.subscribe(feed, { id: "x" }, (d) => seen.push(`b:${d.v}`), () => {});
  expect(t.streams).toHaveLength(1);
  t.streams[0].sink.next({ data: { v: "1" } });
  expect(seen).toEqual(["a:1", "b:1"]);

  leaveA();
  expect(t.streams[0].stopped).toBe(false);
  t.streams[0].sink.next({ data: { v: "2" } });
  expect(seen).toEqual(["a:1", "b:1", "b:2"]);

  leaveB();
  expect(t.streams[0].stopped).toBe(true);
  client.subscribe(feed, { id: "x" }, () => {}, () => {});
  expect(t.streams).toHaveLength(2);
});

test("other variables are another stream", () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  client.subscribe(feed, { id: "x" }, () => {}, () => {});
  client.subscribe(feed, { id: "y" }, () => {}, () => {});
  expect(t.streams).toHaveLength(2);
});

test("a stream that errors or completes is dropped, so the next follower opens a new one", () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const errors: string[] = [];
  client.subscribe(feed, undefined, () => {}, (e) => errors.push(e.message));
  t.streams[0].sink.error(new Error("gone"));
  expect(errors).toEqual(["gone"]);
  client.subscribe(feed, undefined, () => {}, () => {});
  expect(t.streams).toHaveLength(2);
  t.streams[1].sink.complete();
  client.subscribe(feed, undefined, () => {}, () => {});
  expect(t.streams).toHaveLength(3);
});

test("a frame with errors goes to the error callback, not next", () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const frames: unknown[] = [];
  const errors: string[] = [];
  client.subscribe(feed, undefined, (d) => frames.push(d), (e) => errors.push(e.message));
  t.streams[0].sink.next({ errors: [{ message: "refused" }] });
  expect(frames).toEqual([]);
  expect(errors).toEqual(["refused"]);
});

test("a subscription whose variables change shows nothing of the old stream", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const hook = renderHook(({ id }: { id: string }) => useTraxSubscription(feed, { variables: { id } }), {
    wrapper: wrapper(client),
    initialProps: { id: "a" },
  });
  await flush();
  act(() => t.streams[0].sink.next({ data: { v: "from a" } }));
  expect(hook.result.current[0].data).toEqual({ v: "from a" });

  hook.rerender({ id: "b" });
  expect(hook.result.current[0].data).toBeUndefined();
  await flush();
  expect(t.streams[0].stopped).toBe(true);
  expect(t.streams).toHaveLength(2);
  act(() => t.streams[1].sink.next({ data: { v: "from b" } }));
  expect(hook.result.current[0].data).toEqual({ v: "from b" });
});

test("a reducer starts over when the subscription's variables change", async () => {
  const t = fakeTransport();
  const client = new ConsoleClient(t.transport);
  const count = (prev: number | undefined) => (prev ?? 0) + 1;
  const hook = renderHook(({ id }: { id: string }) => useTraxSubscription(feed, { variables: { id } }, count), {
    wrapper: wrapper(client),
    initialProps: { id: "a" },
  });
  await flush();
  act(() => {
    t.streams[0].sink.next({ data: { v: "1" } });
    t.streams[0].sink.next({ data: { v: "2" } });
  });
  expect(hook.result.current[0].data).toBe(2);
  hook.rerender({ id: "b" });
  await flush();
  act(() => t.streams[1].sink.next({ data: { v: "3" } }));
  expect(hook.result.current[0].data).toBe(1);
});
