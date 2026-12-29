import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";

import { irFile } from "../fixtures";
import type { IrDocument } from "../rules/irMachine";
import { checkNames, pascal } from "./model";

// The machine ids the generators take are the ones the C# builder, the feature names and `trax client` take:
// conformance/machine-ids.json lists both sides, and the C# tests read the same file.
const ids = JSON.parse(fs.readFileSync(path.join(path.dirname(irFile("turnstile")), "..", "..", "machine-ids.json"), "utf8")) as {
  accepted: string[];
  refused: string[];
};
const turnstile = JSON.parse(fs.readFileSync(irFile("turnstile"), "utf8")) as IrDocument;

describe("machine ids", () => {
  it.each(ids.accepted)("takes %j", (id) => {
    expect(() => checkNames({ ...turnstile, id })).not.toThrow();
  });

  it.each(ids.refused)("refuses %j", (id) => {
    expect(() => checkNames({ ...turnstile, id })).toThrow(/kebab-case/);
  });

  it("names types by the words between hyphens", () => {
    expect(pascal("ship-to-store")).toBe("ShipToStore");
    expect(pascal("v2-checkout")).toBe("V2Checkout");
  });
});
