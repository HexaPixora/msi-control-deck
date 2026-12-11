import { Minus, Plus } from "lucide-react";
import { useEffect, useState } from "react";
import { Card } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { AutoBoostSettings, AutoBoostStatus } from "@/lib/types";
import { cn } from "@/lib/utils";

// The same limits the agent enforces; it has the final say.
const limits = { onMin: 70, onMax: 95, offMin: 50, gap: 5 };

function Stepper({ label, value, min, max, onChange, disabled }: { label: string; value: number; min: number; max: number; onChange: (value: number) => void; disabled?: boolean }) {
  const step = (by: number) => onChange(Math.min(max, Math.max(min, value + by)));
  const button = "hover:bg-accent focus-visible:ring-ring/50 flex size-6 items-center justify-center rounded outline-none focus-visible:ring-[3px] disabled:opacity-40";
  return (
    <div role="group" aria-label={label} className={cn("bg-muted inline-flex shrink-0 items-center gap-1 rounded-md p-[2px]", disabled && "opacity-50")}>
      <button aria-label={`${label}: lower`} className={button} disabled={disabled || value <= min} onClick={() => step(-1)}>
        <Minus className="size-3" />
      </button>
      <span className="w-11 text-center text-[12px] font-medium tabular-nums" aria-live="polite">
        {value} °C
      </span>
      <button aria-label={`${label}: higher`} className={button} disabled={disabled || value >= max} onClick={() => step(1)}>
        <Plus className="size-3" />
      </button>
    </div>
  );
}

export function CoolingSection({ status, onChanged }: { status: AutoBoostStatus | null | undefined; onChanged: () => void }) {
  const [draft, setDraft] = useState<AutoBoostSettings | null>(null);
  const [note, setNote] = useState<string | null>(null);

  // Start from what the agent holds; after that the draft is what the user sees.
  useEffect(() => {
    if (status && !draft) setDraft(status.settings);
  }, [status, draft]);

  if (!status || !draft) {
    return null;
  }

  const save = async (next: AutoBoostSettings) => {
    setDraft(next);
    try {
      const result = await request<{ applied: boolean; message: string }>("auto-boost-set", JSON.stringify(next));
      setNote(result.applied ? null : result.message);
      if (!result.applied) setDraft(status.settings);
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
      setDraft(status.settings);
    }
    onChanged();
  };

  const state = !draft.enabled ? null : status.active ? "Cooler Boost is on because of this rule." : status.paused ? "Paused: you switched Cooler Boost off. It resumes once the laptop is cool." : null;

  return (
    <section>
      <h2 className="text-muted-foreground mb-1.5 px-1 text-[11px] font-medium tracking-wide uppercase">Cooling</h2>
      <Card>
        <div className="flex items-center gap-3 border-b px-3 py-2.5">
          <div className="min-w-0 flex-1">
            <div className="font-medium">Automatic Cooler Boost</div>
            <div className="text-muted-foreground mt-0.5 text-[11px]">Fans go to full speed when the CPU or GPU gets hot, and back when it has cooled. Works with the panel closed.</div>
          </div>
          <button
            role="switch"
            aria-checked={draft.enabled}
            aria-label="Automatic Cooler Boost"
            onClick={() => void save({ ...draft, enabled: !draft.enabled })}
            className={cn(
              "focus-visible:ring-ring/50 relative inline-flex h-[18px] w-8 shrink-0 items-center rounded-full transition-colors outline-none focus-visible:ring-[3px]",
              draft.enabled ? "bg-primary" : "bg-input",
            )}
          >
            <span className={cn("bg-background block size-3.5 rounded-full shadow transition-transform", draft.enabled ? "translate-x-4" : "translate-x-0.5")} />
          </button>
        </div>
        <div className="flex items-center gap-3 border-b px-3 py-2.5">
          <div className="min-w-0 flex-1">
            <div className="font-medium">Turn on at</div>
            <div className="text-muted-foreground mt-0.5 text-[11px]">After about 10 seconds at or above this.</div>
          </div>
          <Stepper
            label="Turn on at"
            value={draft.onAtC}
            min={Math.max(limits.onMin, draft.offBelowC + limits.gap)}
            max={limits.onMax}
            disabled={!draft.enabled}
            onChange={(onAtC) => void save({ ...draft, onAtC })}
          />
        </div>
        <div className="flex items-center gap-3 px-3 py-2.5">
          <div className="min-w-0 flex-1">
            <div className="font-medium">Turn off below</div>
            <div className="text-muted-foreground mt-0.5 text-[11px]">When the last minute averages under this.</div>
          </div>
          <Stepper
            label="Turn off below"
            value={draft.offBelowC}
            min={limits.offMin}
            max={draft.onAtC - limits.gap}
            disabled={!draft.enabled}
            onChange={(offBelowC) => void save({ ...draft, offBelowC })}
          />
        </div>
        {(state || note) && <div className={cn("border-t px-3 py-2 text-[11px]", note ? "text-warn" : "text-muted-foreground")}>{note ?? state}</div>}
      </Card>
    </section>
  );
}
