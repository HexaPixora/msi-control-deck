import { BatteryCharging, ChevronRight, Eraser, HardDrive, LoaderCircle, MemoryStick, ShieldAlert } from "lucide-react";
import { useState } from "react";
import { formatMinutes } from "@/Battery";
import { CpuSpeed } from "@/CpuSpeed";
import { gpuModeName, useGpuSwitch } from "@/Graphics";
import { Readings } from "@/History";
import { powerSourceValue } from "@/PowerSource";
import { verdictBadge, worstVerdict } from "@/Storage";
import { Badge, Button, Card, Progress, Section, Segmented } from "@/components/ui";
import type { BatteryNow } from "@/lib/battery";
import { request } from "@/lib/bridge";
import type { Run } from "@/lib/controls";
import { useDeviceInfo } from "@/lib/device";
import { useNotify } from "@/lib/notify";
import {
  applyCharge,
  applyCooling,
  applyCpu,
  applyMode,
  chargeOptions,
  coolingOptions,
  cpuMessage,
  currentCharge,
  currentCooling,
  currentCpu,
  currentMode,
  modeOptions,
  optionLabel,
} from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { FreeMemoryResult, GameModeStatus, StatusReport, View } from "@/lib/types";
import { formatBytes } from "@/lib/utils";

/** Shown in place of the controls when the agent cannot read the firmware. */
export function FirmwareMissing({ status }: { status: StatusReport }) {
  return (
    <Card className="border-warn/30 flex shrink-0 items-start gap-2.5 px-4 py-2.5">
      <ShieldAlert className="text-warn mt-0.5 size-4 shrink-0" aria-hidden />
      <div>
        <div className="font-medium">Temperatures and fan are unavailable</div>
        <div className="text-muted-foreground mt-0.5 text-xs">
          {status.elevated ? status.firmware.error : "The agent is running without Administrator rights, so it cannot read the firmware."}
        </div>
      </div>
    </Card>
  );
}

/** Firmware this app was not checked against: every write is refused, so say so above the controls. */
export function UnverifiedNotice({ status }: { status: StatusReport }) {
  const state = status.firmware.state;
  if (!state || state.isVerifiedController) return null;
  return (
    <Badge variant="destructive" className="shrink-0 self-start">
      Unverified firmware {state.controllerVersion}: changes are refused
    </Badge>
  );
}

function Big({ value, rest }: { value: string; rest?: string }) {
  return (
    <div className="mb-2.5 truncate tabular-nums">
      <span className="text-[20px] leading-none font-semibold">{value}</span>
      {rest && <span className="text-muted-foreground"> {rest}</span>}
    </div>
  );
}

function Memory({ status, onChanged }: { status: StatusReport; onChanged: () => void }) {
  const { usedBytes, totalBytes, commitUsedBytes, commitLimitBytes, systemCacheBytes } = status.memory;
  const percent = (usedBytes / totalBytes) * 100;
  const [busy, setBusy] = useState(false);
  const notify = useNotify();

  const free = async () => {
    setBusy(true);
    try {
      const result = await request<FreeMemoryResult>("free-memory");
      notify(result.message, result.freed ? "ok" : "warn");
    } catch (e) {
      notify(e instanceof Error ? e.message : String(e), "warn");
    } finally {
      setBusy(false);
      onChanged();
    }
  };

  return (
    <Section
      icon={<MemoryStick />}
      title="Memory"
      aside={
        <Button variant="outline" className="text-foreground -my-1 h-7" disabled={busy} onClick={() => void free()} title="Trim process memory and clear the standby list. Nothing is closed.">
          {busy ? <LoaderCircle className="size-3.5 animate-spin" /> : <Eraser className="size-3.5" />}
          Free RAM
        </Button>
      }
    >
      <Big value={formatBytes(usedBytes)} rest={`of ${formatBytes(totalBytes)} in use`} />
      <Progress label="Memory in use" value={percent} tone={percent >= 90 ? "destructive" : percent >= 75 ? "warn" : "default"} />
      <div className="text-muted-foreground mt-2 truncate text-xs tabular-nums">
        Committed {formatBytes(commitUsedBytes)} of {formatBytes(commitLimitBytes)} · cache {formatBytes(systemCacheBytes)}
      </div>
    </Section>
  );
}

function MoreButton({ label, onClick }: { label: string; onClick: () => void }) {
  return (
    <button onClick={onClick} aria-label={label} title={label} className="hover:bg-accent hover:text-foreground -my-1 -mr-1.5 flex size-7 items-center justify-center rounded-md transition-colors">
      <ChevronRight className="size-4" aria-hidden />
    </button>
  );
}

function BatteryCard({ status, battery, onOpen }: { status: StatusReport; battery: BatteryNow | null; onOpen: () => void }) {
  const report = status.battery;
  const rate = report?.rateWatts != null && (report.charging || report.discharging) ? ` at ${Math.abs(report.rateWatts).toFixed(0)} W` : "";
  const now = !battery ? "level unknown" : battery.charging ? `charging${rate}` : battery.pluggedIn ? "plugged in, not charging" : `on battery${rate}`;
  const left =
    report?.charging && report.minutesToFull
      ? `${formatMinutes(report.minutesToFull)} to go`
      : report?.discharging && report.minutesToEmpty
        ? `${formatMinutes(report.minutesToEmpty)} left`
        : null;
  const detail = [report?.wearPercent != null && `Wear ${report.wearPercent.toFixed(0)}%`, left].filter(Boolean).join(" · ");
  return (
    <Section icon={<BatteryCharging />} title="Battery" aside={<MoreButton label="Open Battery" onClick={onOpen} />}>
      <Big value={battery ? `${battery.percent}%` : "—"} rest={now} />
      <Progress label="Battery level" value={battery?.percent ?? 0} tone={battery && battery.percent <= 15 && !battery.pluggedIn ? "warn" : "ok"} />
      <div className="text-muted-foreground mt-2 truncate text-xs tabular-nums">{detail || "Windows reports only the level."}</div>
    </Section>
  );
}

/** Space in use over every internal drive, and the worst health verdict. The drives themselves are under Settings › This laptop. */
function StorageCard({ onOpen }: { onOpen: () => void }) {
  const { reply, error } = useDeviceInfo();
  const drives = reply?.device?.drives ?? [];
  const volumes = drives.flatMap((d) => d.volumes);
  const size = volumes.reduce((sum, v) => sum + v.sizeBytes, 0);
  const free = volumes.reduce((sum, v) => sum + v.freeBytes, 0);
  const full = volumes.find((v) => v.verdict === "Bad") ?? volumes.find((v) => v.verdict === "Warn");
  const badge = drives.length ? verdictBadge[worstVerdict(drives)] : null;
  return (
    <Section
      icon={<HardDrive />}
      title="Storage"
      aside={
        <span className="flex items-center gap-1.5">
          {badge && <Badge variant={badge.variant}>{badge.label}</Badge>}
          <MoreButton label="Open the drives" onClick={onOpen} />
        </span>
      }
    >
      <Big value={size ? formatBytes(free) : "—"} rest={size ? `free of ${formatBytes(size)}` : undefined} />
      <Progress label="Storage used" value={size ? (1 - free / size) * 100 : 0} tone={full ? (full.verdict === "Bad" ? "destructive" : "warn") : "default"} />
      <div className="text-muted-foreground mt-2 truncate text-xs tabular-nums">
        {size ? volumes.map((v) => `${v.letter} ${formatBytes(v.freeBytes)} free`).join(" · ") : reply || error ? "Drive details are unavailable." : "Reading the drives…"}
      </div>
    </Section>
  );
}

function Control({ title, aside, children }: { title: string; aside?: React.ReactNode; children: React.ReactNode }) {
  return (
    <div>
      <div className="mb-1.5 flex items-baseline justify-between gap-2">
        <h2 className="font-semibold">{title}</h2>
        {aside && <span className="text-muted-foreground truncate text-xs">{aside}</span>}
      </div>
      {children}
    </div>
  );
}

function LinkRow({ label, value, tone, onClick }: { label: string; value: string; tone?: string; onClick: () => void }) {
  return (
    <button onClick={onClick} className="focus-inset hover:bg-accent/40 flex w-full items-center gap-2 px-4 py-2.5 text-left transition-colors">
      <span className="flex-1 font-medium">{label}</span>
      <span className={tone ?? "text-muted-foreground"}>{value}</span>
      <ChevronRight className="text-muted-foreground size-3.5 shrink-0" aria-hidden />
    </button>
  );
}

/** The everyday controls, ready to use beside the readings. */
function Controls({
  status,
  settings,
  gameMode,
  busy,
  run,
  onOpen,
}: {
  status: StatusReport;
  settings: Settings;
  gameMode: GameModeStatus | null | undefined;
  busy: string | null;
  run: Run;
  onOpen: (view: View) => void;
}) {
  const gpu = useGpuSwitch().info;
  const state = status.firmware.state!;
  const pending = gpu?.available && gpu.switchSupported && gpu.requestedMode !== gpu.currentMode;
  const graphics = !gpu ? "…" : !gpu.available || !gpu.switchSupported ? "Not available" : pending ? `${gpuModeName(gpu.requestedMode)} after shutdown` : gpuModeName(gpu.currentMode);
  const cooling = currentCooling(status);
  const coolingNote = state.coolerBoost ? (
    <span className="text-ok">Cooler Boost on</span>
  ) : cooling === "auto" && status.autoBoost ? (
    `Boost at ${status.autoBoost.settings.onAtC} °C`
  ) : state.fanMode === "Advanced" ? (
    "Fan follows a curve"
  ) : undefined;

  return (
    <section aria-label="Controls" className="bg-card flex flex-col rounded-xl border shadow-sm">
      <div className="flex flex-1 flex-col gap-3.5 p-4">
        <Control title="Mode" aside={settings.pairWindowsPowerMode ? "Windows power mode too" : "Firmware only"}>
          <Segmented
            label="Performance mode"
            value={currentMode(status)}
            disabled={busy !== null}
            options={modeOptions}
            onChange={(mode) => void run("mode", () => applyMode(mode, status, settings.pairWindowsPowerMode), `Mode set to ${optionLabel(modeOptions, mode)}`)}
          />
        </Control>
        <Control title="Cooling" aside={coolingNote}>
          <Segmented
            label="Cooling"
            value={cooling}
            disabled={busy !== null}
            options={coolingOptions}
            onChange={(next) => void run("cooling", () => applyCooling(next, status), `Cooling set to ${optionLabel(coolingOptions, next)}`)}
          />
        </Control>
        {status.cpu && (
          <Control title="CPU speed">
            <CpuSpeed
              label="CPU speed"
              value={currentCpu(status)}
              baseMhz={status.cpu.baseMhz}
              disabled={busy !== null}
              onChange={(cpu) => void run("cpu", () => applyCpu(cpu, status), cpuMessage(cpu))}
            />
          </Control>
        )}
        <Control title="Charge limit" aside={state.chargeLimitPercent == null ? "Off in the firmware" : undefined}>
          <Segmented
            label="Charge limit"
            value={currentCharge(status)}
            disabled={busy !== null}
            options={chargeOptions}
            onChange={(charge) => void run("charge", () => applyCharge(charge, status), `Charge limit set to ${charge}%`)}
          />
        </Control>
      </div>
      <div className="divide-y overflow-hidden rounded-b-xl border-t">
        <LinkRow label="Power source" value={powerSourceValue(status, settings, gameMode)} onClick={() => onOpen("battery")} />
        <LinkRow label="Graphics" value={graphics} tone={pending ? "text-warn" : undefined} onClick={() => onOpen("battery")} />
      </div>
    </section>
  );
}

export function Home({
  status,
  settings,
  battery,
  gameMode,
  busy,
  run,
  onChanged,
  onOpen,
  onDrives,
}: {
  status: StatusReport;
  settings: Settings;
  battery: BatteryNow | null;
  gameMode: GameModeStatus | null | undefined;
  busy: string | null;
  run: Run;
  onChanged: () => void;
  onOpen: (view: View) => void;
  onDrives: () => void;
}) {
  return (
    <>
      <UnverifiedNotice status={status} />
      {status.firmware.state ? (
        <div className="grid grid-cols-[minmax(0,1fr)_328px] xl:grid-cols-[minmax(0,1fr)_360px] gap-3">
          <Readings status={status} />
          <Controls status={status} settings={settings} gameMode={gameMode} busy={busy} run={run} onOpen={onOpen} />
        </div>
      ) : (
        <>
          <FirmwareMissing status={status} />
          <Readings status={status} />
        </>
      )}
      <div className="grid auto-cols-fr grid-flow-col gap-3">
        {settings.showMemory && <Memory status={status} onChanged={onChanged} />}
        <BatteryCard status={status} battery={battery} onOpen={() => onOpen("battery")} />
        <StorageCard onOpen={onDrives} />
      </div>
    </>
  );
}
