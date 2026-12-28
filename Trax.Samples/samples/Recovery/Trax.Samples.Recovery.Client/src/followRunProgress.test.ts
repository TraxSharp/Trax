import { describe, expect, it, vi } from "vitest";
import type { SubscriptionSink } from "@traxsharp/state-machine/client";

// The generated followRunProgress over a socket the test hands frames to.
const socket = vi.hoisted(() => ({
  sink: null as null | SubscriptionSink,
  disposed: 0,
}));
vi.mock("./trax/client.g", async (original) => {
  const { createTraxClient } = await import("@traxsharp/state-machine/client");
  const trax = createTraxClient(() => ({
    subscribe: (_payload, sink) => {
      socket.sink = sink;
      return () => {
        socket.disposed += 1;
      };
    },
    dispose: () => {},
  }));
  trax.configureTrax({ url: "https://host/trax/graphql", socketUrl: "wss://host/trax/graphql" });
  return { ...(await original<typeof import("./trax/client.g")>()), trax };
});

const { followRunProgress } = await import("./trax/progress.g");
const { TraxOperationError } = await import("./trax/client.g");

describe("followRunProgress", () => {
  it.each([{ data: null }, { data: null, errors: [] }, {}])(
    "ends the stream once, with a failure, on a frame with neither data nor an error: %j",
    (frame) => {
      socket.disposed = 0;
      const events: unknown[] = [];
      const ends: unknown[] = [];
      followRunProgress(
        "run-1",
        (event) => events.push(event),
        (error) => ends.push(error),
      );

      socket.sink!.next(frame);
      socket.sink!.complete();

      expect(events).toEqual([]);
      expect(ends).toHaveLength(1);
      expect(ends[0]).toBeInstanceOf(TraxOperationError);
      expect(socket.disposed).toBe(1);
    },
  );
});

describe("followRunProgress on a refusal", () => {
  it("ends the stream once on a frame with errors, and delivers nothing the host sends after it", () => {
    socket.disposed = 0;
    const events: unknown[] = [];
    const ends: unknown[] = [];
    followRunProgress(
      "run-1",
      (event) => events.push(event),
      (error) => ends.push(error),
    );

    socket.sink!.next({ data: null, errors: [{ message: "Not yours.", extensions: { code: "NOT_FOUND" } }] });
    socket.sink!.next({ data: { runProgress: { runId: "run-1", sequence: 1 } } });
    socket.sink!.complete();

    expect(events).toEqual([]);
    expect(ends).toHaveLength(1);
    expect(ends[0]).toBeInstanceOf(TraxOperationError);
    expect(ends[0]).toMatchObject({ code: "NOT_FOUND", message: "Not yours." });
    expect(socket.disposed).toBe(1);
  });
});
