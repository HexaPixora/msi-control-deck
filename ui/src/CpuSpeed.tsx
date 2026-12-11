import { Segmented } from "@/components/ui";
import { clockOptions, cpuOptions, isClock, type CpuLimit } from "@/lib/profiles";

/**
 * The CPU speed choice as two rows: the processor-state limit and the steady
 * clock. Both show the same single choice, so they can never disagree: a clock
 * cap runs with the limit at Turbo, and any other limit has the clock Off.
 */
export function CpuSpeed({
  label,
  value,
  onChange,
  disabled,
}: {
  label: string;
  value: CpuLimit | null;
  onChange: (value: CpuLimit) => void;
  disabled?: boolean;
}) {
  const limit = value === null ? null : isClock(value) ? "100" : value;
  const clock = value === null ? null : isClock(value) ? value : "0";
  return (
    <div className="space-y-1.5">
      <Segmented label={`${label} limit`} value={limit} disabled={disabled} options={cpuOptions} onChange={onChange} />
      <Segmented
        label={`${label} steady clock`}
        value={clock}
        disabled={disabled}
        options={clockOptions}
        onChange={(next) => onChange(next === "0" ? "100" : next)}
      />
    </div>
  );
}
