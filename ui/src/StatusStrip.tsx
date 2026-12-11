import { BatteryCharging, BatteryMedium, Check, Cpu, Fan, LoaderCircle, MonitorCog, Pencil, Zap } from "lucide-react";
import { requestGraph, type GraphKind } from "@/History";
import { useElapsed, type LagDetective } from "@/LagReport";
import type { BatteryNow } from "@/lib/battery";
import { clock } from "@/lib/lag";
import type { Run } from "@/lib/controls";
import { applyProfile, builtInProfiles, describe, isActive, type Profile } from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";
import { cn } from "@/lib/utils";

export function tempTone(celsius: number) {
  if (celsius >= 90) return "text-destructive";
  if (celsius >= 80) return "text-warn";
  return "text-foreground";
}

function Tile({
  icon,
  label,
  value,
  unit,
  tone,
  extra,
  title,
  onClick,
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
  unit: string;
  tone?: string;
  extra?: React.ReactNode;
  title: string;
  onClick: () => void;
}) {
  return (
    <button
      onClick={onClick}
      title={title}
      aria-label={title}
      className="bg-card hover:bg-accent/50 flex min-w-0 flex-col items-start gap-1 rounded-[10px] border px-[7px] py-[7px] text-left shadow-xs transition-colors"
    >
      <span className="text-muted-foreground flex items-center gap-1 text-[10.5px] leading-none [&>svg]:size-[11px] [&>svg]:shrink-0">
        {icon}
        {label}
      </span>
      <span className={cn("flex items-center gap-[3px] text-[15px] leading-none font-semibold whitespace-nowrap tabular-nums", tone)}>
        {value}
        <span className="text-muted-foreground text-[10px] font-normal">{unit}</span>
        {extra}
      </span>
    </button>
  );
}

/** The lag detective's badge while it records: a running clock, and one click to the report. */
export function RecordingBadge({ lag, onOpen }: { lag: LagDetective; onOpen: () => void }) {
  const status = lag.status;
  const elapsed = useElapsed(status?.recording ? status.startedAt : null);
  if (!status?.recording) return null;
  return (
    <button
      onClick={onOpen}
      title="The lag detective is recording. Open it on the Performance tab."
      className="border-destructive/30 bg-destructive/10 hover:bg-destructive/15 inline-flex h-[22px] max-w-full min-w-0 items-center gap-1.5 rounded-md border px-2 text-[11px] font-medium transition-colors"
    >
      <span aria-hidden className="bg-destructive size-1.5 shrink-0 animate-pulse rounded-full" />
      <span className="shrink-0 tabular-nums">Recording {clock(elapsed)}</span>
      <span className="text-muted-foreground truncate">· {status.mode === "auto" && status.game ? status.game : "until you stop it"}</span>
    </button>
  );
}

/**
 * Small badges for things running now, under the status strip. Hidden while empty.
 * Holds the lag detective's RecordingBadge and Game Mode's GameModeBadge.
 */
export function RunningBadges({ children }: { children: React.ReactNode }) {
  return (
    <div aria-label="Running now" className="flex flex-wrap gap-1.5 px-3 empty:hidden">
      {children}
    </div>
  );
}

/** Live numbers at the top of every tab. Each tile opens the tab that controls it. */
export function StatusStrip({ status, battery, onOpen }: { status: StatusReport | null; battery: BatteryNow | null; onOpen: (tab: "performance" | "battery") => void }) {
  const state = status?.firmware.state ?? null;
  const speed = status?.cpu?.speedMhz;
  const ghz = speed != null ? (speed / 1000).toFixed(1) : "—";
  const graph = (kind: GraphKind) => () => {
    onOpen("performance");
    requestGraph(kind);
  };

  return (
    <div className="grid grid-cols-5 gap-1.5 px-3" aria-label="Status">
      <Tile
        icon={<Cpu />}
        label="CPU"
        value={state ? String(state.cpuTemperatureC) : "—"}
        unit="°C"
        tone={state ? tempTone(state.cpuTemperatureC) : undefined}
        title={state ? `CPU ${state.cpuTemperatureC} °C. Open its history.` : "CPU temperature unavailable. Open its history."}
        onClick={graph("temp")}
      />
      <Tile
        icon={<MonitorCog />}
        label="GPU"
        value={state ? String(state.gpuTemperatureC) : "—"}
        unit="°C"
        tone={state ? tempTone(state.gpuTemperatureC) : undefined}
        title={state ? `GPU ${state.gpuTemperatureC} °C. Open its history.` : "GPU temperature unavailable. Open its history."}
        onClick={graph("temp")}
      />
      <Tile
        icon={<Fan className={cn(state?.coolerBoost && "animate-spin")} />}
        label="Fan"
        value={state ? String(state.fanRpm) : "—"}
        unit="rpm"
        title={state ? `Fan ${state.fanRpm} RPM${state.coolerBoost ? ", Cooler Boost on" : ""}. Open its history.` : "Fan speed unavailable. Open its history."}
        onClick={graph("fan")}
      />
      <Tile icon={<Zap />} label="Speed" value={ghz} unit="GHz" title={speed != null ? `CPU running at ${ghz} GHz. Open its history.` : "CPU speed unknown. Open its history."} onClick={graph("speed")} />
      <Tile
        icon={battery?.charging ? <BatteryCharging /> : <BatteryMedium />}
        label="Battery"
        value={battery ? String(battery.percent) : "—"}
        unit="%"
        extra={battery?.charging && <Zap className="text-ok size-[11px] fill-current" aria-hidden />}
        title={battery ? `Battery ${battery.percent}%, ${battery.charging ? "charging" : battery.pluggedIn ? "plugged in" : "on battery"}. Open Battery.` : "Battery level unknown. Open Battery."}
        onClick={() => onOpen("battery")}
      />
    </div>
  );
}

/** Every profile as a chip. The active one is marked; picking another applies it. */
export function ProfileChips({
  status,
  settings,
  busy,
  run,
  onEdit,
}: {
  status: StatusReport;
  settings: Settings;
  busy: string | null;
  run: Run;
  onEdit: () => void;
}) {
  const profiles: Profile[] = [...builtInProfiles, ...settings.profiles];
  return (
    <div className="no-scrollbar flex gap-1.5 overflow-x-auto px-3 py-0.5">
      <div role="radiogroup" aria-label="Profile" className="flex gap-1.5">
        {profiles.map((profile) => {
          const active = isActive(profile, status);
          return (
            <button
              key={profile.id}
              role="radio"
              aria-checked={active}
              disabled={busy !== null}
              title={describe(profile)}
              onClick={() => !active && void run(profile.id, () => applyProfile(profile, status, settings.pairWindowsPowerMode), `${profile.name} profile applied`)}
              className={cn(
                "flex h-7 shrink-0 items-center gap-1.5 rounded-full border px-3 text-xs font-medium whitespace-nowrap transition-colors disabled:opacity-60",
                active ? "border-brand bg-brand/10 text-brand" : "bg-card hover:bg-accent/50 shadow-xs",
              )}
            >
              {busy === profile.id ? <LoaderCircle className="size-3 animate-spin" aria-hidden /> : active && <Check className="size-3" strokeWidth={2.5} aria-hidden />}
              {profile.name}
            </button>
          );
        })}
      </div>
      <button
        onClick={onEdit}
        aria-label="Edit profiles"
        className="text-muted-foreground hover:text-foreground flex h-7 shrink-0 items-center gap-1.5 rounded-full border border-dashed px-2.5 text-xs whitespace-nowrap transition-colors"
      >
        <Pencil className="size-3" aria-hidden />
        Edit
      </button>
    </div>
  );
}
