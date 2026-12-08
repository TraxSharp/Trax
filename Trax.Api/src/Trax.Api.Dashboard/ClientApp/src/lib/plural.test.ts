import { describe, expect, it } from "vitest";
import { plural } from "./plural";

describe("plural", () => {
  it("names one with the singular", () => {
    expect(plural(1, "dead letter", "dead letters")).toBe("1 dead letter");
  });

  it("names none and many with the plural", () => {
    expect(plural(0, "run", "runs")).toBe("0 runs");
    expect(plural(3, "work queue entry", "work queue entries")).toBe("3 work queue entries");
  });
});
