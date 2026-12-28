// The IR format: the contract between the IR the C# engine exports (IrExporter) and the TypeScript engine that
// interprets it, including the factory call a generated twin makes. A twin generated with specifier imports runs on
// whichever @traxsharp/state-machine the consumer installed, which need not be the engine that generated it, so it
// carries the format it was generated for and the engine refuses one it cannot read.
//
// The package's version is no measure of this: every Trax release bumps it, most without touching the IR. The format
// changes only when the contract does. Bump irFormatVersion when the IR gains something an engine reading the
// previous format would misread or ignore (a new section, rule or reduction, a changed meaning), together with
// IrExporter.FormatVersion in Trax.StateMachine, which IrFormatParityTests holds equal to it. Raise
// oldestIrFormatRead only when this engine stops reading an older format.

/** The IR format this engine reads and its generators write. */
export const irFormatVersion = 2;

/** The oldest IR format this engine still reads. */
export const oldestIrFormatRead = 1;

/**
 * The oldest format that holds everything `ir` uses: 2 when it has a transition's `checks`, the `age` rule or a
 * `lookup` source, which format 2 added, and 1 otherwise. A twin records this rather than irFormatVersion, so a twin
 * of a machine that uses none of them still runs on an engine that reads only format 1. When irFormatVersion goes up,
 * add what the new format adds here.
 */
export function irFormatNeededBy(ir: unknown): number {
  let needed = oldestIrFormatRead;
  const visit = (node: unknown): void => {
    if (Array.isArray(node)) {
      node.forEach(visit);
      return;
    }
    if (node === null || typeof node !== "object") return;
    const record = node as Record<string, unknown>;
    if (Array.isArray(record.checks) || record.rule === "age" || record.source === "lookup") needed = 2;
    Object.values(record).forEach(visit);
  };
  visit(ir);
  return needed;
}

/**
 * Throws unless this engine reads the IR format `irFormat` names. An IR without one (a committed `ir.json`, or a twin
 * generated before the format was recorded) is not checked.
 */
export function requireReadableIrFormat(irFormat: unknown): void {
  if (irFormat === undefined) return;
  if (typeof irFormat !== "number" || !Number.isInteger(irFormat))
    throw new Error(
      `This state-machine IR names its format as ${JSON.stringify(irFormat)}, which is not a format number. ` +
        "Regenerate the twin (trax machine generate).",
    );
  if (irFormat > irFormatVersion)
    throw new Error(
      `This state-machine twin was generated for IR format ${irFormat}, but the installed ` +
        `@traxsharp/state-machine reads only up to format ${irFormatVersion}. Upgrade @traxsharp/state-machine to the ` +
        "version of the trax tool that generated the twin, or regenerate the twin with the trax tool matching " +
        "the installed package (trax machine generate).",
    );
  if (irFormat < oldestIrFormatRead)
    throw new Error(
      `This state-machine twin was generated for IR format ${irFormat}, which the installed ` +
        `@traxsharp/state-machine no longer reads (formats ${oldestIrFormatRead} to ${irFormatVersion}). ` +
        "Regenerate the twin with the trax tool matching the installed package (trax machine generate).",
    );
}
