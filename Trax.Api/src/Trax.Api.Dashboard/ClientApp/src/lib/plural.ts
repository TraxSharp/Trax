/** A count with its noun, singular for one and plural otherwise: "1 run", "3 runs". */
export function plural(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}
