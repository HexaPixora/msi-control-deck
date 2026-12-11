import { useCallback, useState } from "react";
import { useNotify } from "./notify";

export type Run = (what: string, action: () => Promise<string | null>, done: string) => Promise<void>;

/**
 * Runs one change at a time for the profile chips and every tab, so a second change
 * cannot start while the first is still being written. Says what happened either way,
 * then refreshes the numbers.
 */
export function useControls(onChanged: () => void) {
  const [busy, setBusy] = useState<string | null>(null);
  const notify = useNotify();

  const run = useCallback<Run>(
    async (what, action, done) => {
      setBusy(what);
      try {
        const problem = await action();
        notify(problem ?? done, problem ? "warn" : "ok");
      } catch (e) {
        notify(e instanceof Error ? e.message : String(e), "warn");
      } finally {
        setBusy(null);
        onChanged();
      }
    },
    [notify, onChanged],
  );

  return { busy, run };
}
