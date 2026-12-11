import { Minus, Plus } from "lucide-react";
import { useEffect, useState } from "react";
import { request } from "@/lib/bridge";
import { useNotify } from "@/lib/notify";
import type { AutoBoostSettings, AutoBoostStatus } from "@/lib/types";
import { cn } from "@/lib/utils";

// The same limits the agent enforces; it has the final say.
const limits = { onMin: 70, onMax: 95, offMin: 50, gap: 5 };

function Stepper({ label, value, min, max, onChange }: { label: string; value: number; min: number; max: number; onChange: (value: number) => void }) {
  const step = (by: number) => onChange(Math.min(max, Math.max(min, value + by)));
  const button = "hover:bg-accent flex size-6 items-center justify-center rounded disabled:opacity-40";
  return (
    <div role="group" aria-label={label} className="bg-muted inline-flex shrink-0 items-center gap-1 rounded-md p-[2px]">
      <button aria-label={`${label}: lower`} className={button} disabled={value <= min} onClick={() => step(-1)}>
        <Minus className="size-3" />
      </button>
      <span className="w-11 text-center text-[12px] font-medium tabular-nums" aria-live="polite">
        {value} °C
      </span>
      <button aria-label={`${label}: higher`} className={button} disabled={value >= max} onClick={() => step(1)}>
        <Plus className="size-3" />
      </button>
    </div>
  );
}

/** The two temperatures of the automatic Cooler Boost rule. Shown while cooling is set to Auto. */
export function CoolingThresholds({ status, onChanged }: { status: AutoBoostStatus; onChanged: () => void }) {
  const [draft, setDraft] = useState<AutoBoostSettings>(status.settings);
  const [note, setNote] = useState<string | null>(null);
  const notify = useNotify();

  // Follow the agent when the rule is switched on or off elsewhere.
  useEffect(() => setDraft((current) => ({ ...current, enabled: status.settings.enabled })), [status.settings.enabled]);

  const save = async (next: AutoBoostSettings) => {
    setDraft(next);
    try {
      const result = await request<{ applied: boolean; message: string }>("auto-boost-set", JSON.stringify(next));
      setNote(result.applied ? null : result.message);
      if (result.applied) notify(`Saved: fans to full at ${next.onAtC} °C, back to normal below ${next.offBelowC} °C`);
      else setDraft(status.settings);
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
      setDraft(status.settings);
    }
    onChanged();
  };

  const state = status.active
    ? "Cooler Boost is on because of this rule."
    : status.paused
      ? "Paused: you switched Cooler Boost off. It resumes once the laptop is cool."
      : null;

  return (
    <>
      <div className="flex items-center gap-3 border-b px-3 py-2">
        <div className="min-w-0 flex-1">
          <div className="font-medium">Fans to full at</div>
          <div className="text-muted-foreground mt-0.5 text-[11px]">After about 10 seconds at or above this.</div>
        </div>
        <Stepper label="Turn on at" value={draft.onAtC} min={Math.max(limits.onMin, draft.offBelowC + limits.gap)} max={limits.onMax} onChange={(onAtC) => void save({ ...draft, onAtC })} />
      </div>
      <div className="flex items-center gap-3 px-3 py-2">
        <div className="min-w-0 flex-1">
          <div className="font-medium">Back to normal below</div>
          <div className="text-muted-foreground mt-0.5 text-[11px]">When the last minute averages under this.</div>
        </div>
        <Stepper label="Turn off below" value={draft.offBelowC} min={limits.offMin} max={draft.onAtC - limits.gap} onChange={(offBelowC) => void save({ ...draft, offBelowC })} />
      </div>
      {(state || note) && <div className={cn("border-t px-3 py-2 text-[11px]", note ? "text-warn" : "text-muted-foreground")}>{note ?? state}</div>}
    </>
  );
}
