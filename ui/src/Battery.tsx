import type { BatteryReport } from "@/lib/types";
import { cn } from "@/lib/utils";

/** "45 min", "2h 07m". */
export function formatMinutes(minutes: number): string {
  if (minutes < 60) return `${minutes} min`;
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return `${h}h ${String(m).padStart(2, "0")}m`;
}

export function Figure({ label, value, detail, title, tone }: { label: string; value: string; detail?: string; title?: string; tone?: string }) {
  return (
    <div className="min-w-0" title={title}>
      <div className="text-muted-foreground truncate text-[10px]">{label}</div>
      <div className={cn("truncate text-[13px] font-semibold tabular-nums", tone)}>{value}</div>
      {detail && <div className="text-muted-foreground truncate text-[10px] tabular-nums">{detail}</div>}
    </div>
  );
}

/** Wear, cycles, power and time left, as Windows reports them. Read-only. */
export function BatteryHealth({ battery, chargeLimitPercent }: { battery: BatteryReport; chargeLimitPercent?: number | null }) {
  if (!battery.present) {
    return <div className="text-muted-foreground mt-1.5 px-1 text-[11px]">{battery.error ?? "Windows reports no battery."}</div>;
  }

  const { wearPercent: wear, fullChargeCapacityWh: full, designCapacityWh: design, rateWatts: rate } = battery;
  const limited = chargeLimitPercent != null && chargeLimitPercent < 100;

  const power = battery.charging
    ? { label: "Charging", value: rate != null ? `${rate.toFixed(1)} W` : "—" }
    : battery.discharging
      ? { label: "Discharging", value: rate != null ? `${Math.abs(rate).toFixed(1)} W` : "—" }
      : { label: "Power", value: battery.pluggedIn ? "Not charging" : "—" };

  const time = battery.charging
    ? {
        label: limited ? `To ${chargeLimitPercent}%` : "To full",
        value: battery.minutesToFull == null ? "—" : battery.minutesToFull === 0 ? "Almost" : formatMinutes(battery.minutesToFull),
      }
    : battery.discharging
      ? { label: "Time left", value: battery.minutesToEmpty != null ? formatMinutes(battery.minutesToEmpty) : "—" }
      : { label: "Time", value: battery.pluggedIn ? "Plugged in" : "—" };

  return (
    <div className="mt-2 grid grid-cols-4 gap-2 px-1">
      <Figure
        label="Wear"
        value={wear != null ? `${wear.toFixed(wear >= 10 ? 0 : 1)}%` : "—"}
        detail={full != null && design != null ? `${full.toFixed(1)}/${design.toFixed(1)} Wh` : undefined}
        title={full != null && design != null ? `Holds ${full.toFixed(1)} Wh of the ${design.toFixed(1)} Wh it was made for.` : "Windows does not report the battery's capacity."}
        tone={wear != null && wear >= 40 ? "text-warn" : undefined}
      />
      <Figure
        label="Cycles"
        value={battery.cycleCount != null ? battery.cycleCount.toLocaleString() : "—"}
        detail={battery.cycleCount == null ? "Not reported" : undefined}
        title={battery.cycleCount != null ? "Full charge cycles counted by the battery." : "This battery does not report a cycle count."}
      />
      <Figure label={power.label} value={power.value} title="Charge or discharge rate, from Windows." />
      <Figure label={time.label} value={time.value} title={battery.charging && limited ? "Counts to the charge limit." : undefined} />
    </div>
  );
}
