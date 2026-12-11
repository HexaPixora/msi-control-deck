import { ChevronDown } from "lucide-react";
import { useState } from "react";
import { Segmented } from "@/components/ui";
import { cpuBelowChoices, cpuChoices, cpuMainChoices, isBelowBase, type CpuLimit } from "@/lib/profiles";
import { cn } from "@/lib/utils";

/**
 * The CPU speed choice as one control: Turbo, the clock caps and Base in one row,
 * the two caps below the base clock under More. One value, so the rows can never
 * disagree; the row that does not hold it shows nothing chosen.
 */
export function CpuSpeed({
  label,
  value,
  onChange,
  disabled,
  baseMhz,
}: {
  label: string;
  value: CpuLimit | null;
  onChange: (value: CpuLimit) => void;
  disabled?: boolean;
  /** The CPU's base clock, to say what Base means on this laptop. */
  baseMhz?: number | null;
}) {
  const below = isBelowBase(value);
  const [more, setMore] = useState(below);
  // A choice below base keeps its row open, so the chosen button stays in sight.
  const open = more || below;
  const choice = cpuChoices.find((c) => c.value === value);
  const base = baseMhz ? `${(baseMhz / 1000).toFixed(1)} GHz ` : "";
  const hint = choice ? (choice.value === "99" ? `No turbo: stays at or below the ${base}base clock. Much cooler and quieter, a little slower.` : choice.hint) : null;

  return (
    <div>
      <Segmented label={label} value={below ? null : value} disabled={disabled} options={cpuMainChoices} onChange={onChange} />
      {open && (
        <div className="enter mt-1.5 flex items-center gap-2">
          <span className="text-muted-foreground text-[11px] whitespace-nowrap">Below base</span>
          <Segmented label={`${label}, below base`} value={below ? value : null} disabled={disabled} options={cpuBelowChoices} onChange={onChange} />
        </div>
      )}
      <div className="mt-2 flex items-start gap-2">
        <div className="text-muted-foreground min-w-0 flex-1 text-[11px]">{hint ?? "Windows holds a setting not offered here. Pick one to replace it."}</div>
        <button
          aria-expanded={open}
          disabled={below}
          title={below ? "Pick a speed in the top row to close this" : undefined}
          onClick={() => setMore(!more)}
          className={cn("text-brand -my-0.5 inline-flex shrink-0 items-center gap-0.5 rounded-md px-1.5 py-0.5 text-[11.5px] font-medium", "hover:bg-accent disabled:text-muted-foreground disabled:opacity-60")}
        >
          {open ? "Less" : "More"}
          <ChevronDown className={cn("size-3 transition-transform", open && "rotate-180")} aria-hidden />
        </button>
      </div>
    </div>
  );
}
