import { BatteryCharging, ChevronRight, Cpu, Eraser, Fan, Gauge, Layers, LoaderCircle, MemoryStick, PlugZap, ShieldAlert } from "lucide-react";
import { useState } from "react";
import { Badge, Button, Card, IconTile, Progress, Section } from "@/components/ui";
import { gpuModeName, useGpuSwitch } from "@/Graphics";
import { powerSourceValue } from "@/PowerSource";
import { StorageSection } from "@/Storage";
import { request } from "@/lib/bridge";
import { useNotify } from "@/lib/notify";
import { chargeOptions, coolingOptions, cpuName, currentCharge, currentCooling, currentCpu, currentMode, modeOptions } from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { FreeMemoryResult, GameModeStatus, StatusReport } from "@/lib/types";
import { formatBytes } from "@/lib/utils";

/** Shown in place of the controls when the agent cannot read the firmware. */
export function FirmwareMissing({ status }: { status: StatusReport }) {
  return (
    <Card className="border-warn/30 flex shrink-0 items-start gap-2.5 px-3 py-2.5">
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
        <Button variant="outline" className="text-foreground -my-1 h-6 px-2 text-[11px]" disabled={busy} onClick={() => void free()} title="Trim process memory and clear the standby list. Nothing is closed.">
          {busy ? <LoaderCircle className="size-3 animate-spin" /> : <Eraser className="size-3" />}
          Free RAM
        </Button>
      }
    >
      <div className="tabular-nums">
        <span className="font-semibold">{formatBytes(usedBytes)}</span>
        <span className="text-muted-foreground"> of {formatBytes(totalBytes)}</span>
      </div>
      <div className="mt-2">
        <Progress label="Memory in use" value={percent} tone={percent >= 90 ? "destructive" : percent >= 75 ? "warn" : "default"} />
      </div>
      <div className="text-muted-foreground mt-2 flex justify-between text-[11px] tabular-nums">
        <span>
          Committed {formatBytes(commitUsedBytes)} / {formatBytes(commitLimitBytes)}
        </span>
        <span>Cache {formatBytes(systemCacheBytes)}</span>
      </div>
    </Section>
  );
}

function OverviewRow({ icon, label, value, tone, onClick }: { icon: React.ReactNode; label: string; value: string; tone?: string; onClick: () => void }) {
  return (
    <button onClick={onClick} className="focus-inset hover:bg-accent/40 flex w-full items-center gap-2.5 border-t px-3 py-2 text-left transition-colors">
      <IconTile>{icon}</IconTile>
      <span className="flex-1 font-medium">{label}</span>
      <span className={tone ?? "text-muted-foreground"}>{value}</span>
      <ChevronRight className="text-muted-foreground size-3.5 shrink-0" aria-hidden />
    </button>
  );
}

const label = <T extends string>(options: { value: T; label: string }[], value: T | null) => options.find((o) => o.value === value)?.label ?? "Mixed";

/** What is set now, one row per control, each opening the tab where it can be changed. */
function Overview({
  status,
  settings,
  gameMode,
  onOpen,
  onPowerSource,
}: {
  status: StatusReport;
  settings: Settings;
  gameMode: GameModeStatus | null | undefined;
  onOpen: (tab: "performance" | "battery") => void;
  onPowerSource: () => void;
}) {
  const gpu = useGpuSwitch().info;
  const state = status.firmware.state!;
  const pending = gpu?.available && gpu.switchSupported && gpu.requestedMode !== gpu.currentMode;
  const graphics = !gpu ? "…" : !gpu.available || !gpu.switchSupported ? "Not available" : pending ? `${gpuModeName(gpu.requestedMode)} after shutdown` : gpuModeName(gpu.currentMode);
  const charge = state.chargeLimitPercent == null ? "Off" : label(chargeOptions, currentCharge(status));
  const cooling = label(coolingOptions, currentCooling(status));

  return (
    <section aria-labelledby="overview-title" className="bg-card shrink-0 overflow-hidden rounded-xl border shadow-sm">
      <h2 id="overview-title" className="text-muted-foreground px-3 pt-2.5 pb-1.5 text-[11px] font-medium tracking-wide uppercase">
        Right now
      </h2>
      <OverviewRow icon={<Gauge />} label="Mode" value={label(modeOptions, currentMode(status))} onClick={() => onOpen("performance")} />
      <OverviewRow
        icon={<Fan />}
        label="Cooling"
        value={state.coolerBoost ? `${cooling}, boosting` : state.fanMode === "Advanced" ? `${cooling}, fan curve` : cooling}
        tone={state.coolerBoost ? "text-ok" : undefined}
        onClick={() => onOpen("performance")}
      />
      {status.cpu && <OverviewRow icon={<Cpu />} label="CPU speed" value={cpuName(currentCpu(status)) ?? "Mixed"} onClick={() => onOpen("performance")} />}
      <OverviewRow icon={<PlugZap />} label="Power source" value={powerSourceValue(status, settings, gameMode)} onClick={onPowerSource} />
      <OverviewRow icon={<BatteryCharging />} label="Charge limit" value={charge} onClick={() => onOpen("battery")} />
      <OverviewRow icon={<Layers />} label="Graphics" value={graphics} tone={pending ? "text-warn" : undefined} onClick={() => onOpen("battery")} />
    </section>
  );
}

export function Home({
  status,
  settings,
  gameMode,
  onChanged,
  onOpen,
  onPowerSource,
}: {
  status: StatusReport;
  settings: Settings;
  gameMode: GameModeStatus | null | undefined;
  onChanged: () => void;
  onOpen: (tab: "performance" | "battery") => void;
  onPowerSource: () => void;
}) {
  return (
    <>
      {status.firmware.state ? (
        <>
          <UnverifiedNotice status={status} />
          <Overview status={status} settings={settings} gameMode={gameMode} onOpen={onOpen} onPowerSource={onPowerSource} />
        </>
      ) : (
        <FirmwareMissing status={status} />
      )}
      {settings.showMemory && <Memory status={status} onChanged={onChanged} />}
      <StorageSection />
    </>
  );
}
