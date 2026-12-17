import { useEffect, useState } from "react";
import { ApiError } from "./http";
import { readRun } from "./shop";
import type { Run, RunState } from "./types";

const POLL_MS = 1000;
const FINISHED: RunState[] = ["Completed", "Failed", "Cancelled"];

// A run as the hub records it, read again every second until it ends. The hub pushes nothing.
export function useRunProgress(runId: string) {
  const [run, setRun] = useState<Run | null>(null);

  useEffect(() => {
    let stopped = false;
    let timer: ReturnType<typeof setTimeout> | undefined;
    setRun(null);

    async function read() {
      try {
        const next = await readRun(runId);
        if (stopped) return;
        setRun(next);
        if (FINISHED.includes(next.state)) return;
      } catch (e) {
        // The hub refused (a run that is not the caller's, say): asking again changes nothing.
        if (stopped || e instanceof ApiError) return;
      }
      timer = setTimeout(() => void read(), POLL_MS);
    }

    void read();
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [runId]);

  return { state: run?.state ?? null, steps: run?.steps ?? [], failure: run?.failure ?? null };
}
