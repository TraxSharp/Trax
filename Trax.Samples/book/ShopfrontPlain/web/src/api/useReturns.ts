import { useEffect, useState } from "react";
import { ApiError } from "./http";
import type { ReturnRow } from "./types";

const POLL_MS = 2000;

// The "returns" view, read again every two seconds while the page is open. The hub pushes nothing,
// so a change shows up at the next read.
export function useReturns(read: () => Promise<ReturnRow[]>) {
  const [returns, setReturns] = useState<ReturnRow[]>([]);
  const [tick, setTick] = useState(0);

  useEffect(() => {
    let stopped = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    async function poll() {
      try {
        const rows = await read();
        if (stopped) return;
        setReturns(rows);
      } catch (e) {
        // The hub refused (a customer on the staff list, say): asking again changes nothing.
        if (stopped || e instanceof ApiError) return;
      }
      timer = setTimeout(() => void poll(), POLL_MS);
    }

    void poll();
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [read, tick]);

  // Reads again now, after a move of the page's own.
  return { returns, refresh: () => setTick((t) => t + 1) };
}
