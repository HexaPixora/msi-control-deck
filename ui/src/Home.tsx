import { Cpu, Eraser, Fan, LoaderCircle, MonitorCog, ShieldAlert } from "lucide-react";
import { useState } from "react";
import { Badge, Button, Card, Progress, SectionTitle, Segmented } from "@/components/ui";
import { BatteryHealth } from "@/Battery";
import { CoolingThresholds } from "@/Cooling";
import { GraphicsSection } from "@/Graphics";
import { request } from "@/lib/bridge";
import {
  applyCharge,
  applyCooling,
  applyCpu,
  applyMode,
  applyProfile,
  builtInProfiles,
  chargeOptions,
  coolingOptions,
  cpuOptions,
  currentCharge,
  currentCooling,
  currentCpu,
  currentMode,
  describe,
  isActive,
  modeOptions,
  type Profile,
} from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { CpuStatus, FreeMemoryResult, StatusReport } from "@/lib/types";
import { cn, formatBytes } from "@/lib/utils";

function tempTone(celsius: number) {
  if (celsius >= 90) return "text-destructive";
  if (celsius >= 80) return "text-warn";
  return "text-foreground";
}

function Stat({ icon, label, value, unit, tone }: { icon: React.ReactNode; label: string; value: string; unit: string; tone?: string }) {
  return (
    <Card className="flex-1 px-3 py-2.5">
      <div className="text-muted-foreground flex items-center gap-1.5 text-[11px]">
        {icon}
        {label}
      </div>
      <div className={cn("mt-1 text-xl leading-none font-semibold tabular-nums", tone)}>
        {value}
        <span className="text-muted-foreground ml-1 text-[11px] font-normal">{unit}</span>
      </div>
    </Card>
  );
}

function Memory({ status, onChanged }: { status: StatusReport; onChanged: () => void }) {
  const { usedBytes, totalBytes, commitUsedBytes, commitLimitBytes, systemCacheBytes } = status.memory;
  const percent = (usedBytes / totalBytes) * 100;
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<FreeMemoryResult | null>(null);

  const free = async () => {
    setBusy(true);
    setResult(null);
    try {
      setResult(await request<FreeMemoryResult>("free-memory"));
    } catch (e) {
      setResult({ freed: false, message: e instanceof Error ? e.message : String(e), freedBytes: 0, failures: [] });
    } finally {
      setBusy(false);
      onChanged();
    }
  };

  return (
    <section>
      <SectionTitle>Memory</SectionTitle>
      <Card className="px-3 py-2.5">
        <div className="flex items-center justify-between gap-2">
          <span className="flex-1 tabular-nums">
            <span className="font-semibold">{formatBytes(usedBytes)}</span>
            <span className="text-muted-foreground"> of {formatBytes(totalBytes)}</span>
          </span>
          <Button variant="outline" className="h-6 px-2 text-[11px]" disabled={busy} onClick={() => void free()} title="Trim process memory and clear the standby list. Nothing is closed.">
            {busy ? <LoaderCircle className="size-3 animate-spin" /> : <Eraser className="size-3" />}
            Free RAM
          </Button>
        </div>
        {result && (
          <div role="status" className={cn("mt-1.5 text-[11px]", result.freed ? "text-ok" : "text-warn")}>
            {result.message}
          </div>
        )}
        <div className="mt-2">
          <Progress value={percent} tone={percent >= 90 ? "destructive" : percent >= 75 ? "warn" : "default"} />
        </div>
        <div className="text-muted-foreground mt-2 flex justify-between text-[11px] tabular-nums">
          <span>
            Committed {formatBytes(commitUsedBytes)} / {formatBytes(commitLimitBytes)}
          </span>
          <span>Cache {formatBytes(systemCacheBytes)}</span>
        </div>
      </Card>
    </section>
  );
}

/** Speed now, and whether something is holding the CPU back. Read-only. */
function CpuMeter({ cpu }: { cpu: CpuStatus }) {
  if (cpu.error) return <div className="text-muted-foreground mt-1.5 px-1 text-[11px]">{cpu.error}</div>;
  const ghz = cpu.speedMhz != null ? (cpu.speedMhz / 1000).toFixed(1) : null;
  const held = cpu.limitPercent != null && cpu.limitPercent < 100;
  const mixed = cpu.maxStateAcPercent !== cpu.maxStateDcPercent;
  return (
    <div className="mt-1.5 flex justify-between gap-2 px-1 text-[11px] tabular-nums">
      <span className="text-muted-foreground">{ghz ? `${ghz} GHz now` : "Speed unknown"}{cpu.baseMhz ? ` · base ${(cpu.baseMhz / 1000).toFixed(1)} GHz` : ""}</span>
      {mixed ? (
        <span className="text-muted-foreground">
          Plugged in {cpu.maxStateAcPercent}%, battery {cpu.maxStateDcPercent}%
        </span>
      ) : held ? (
        <span className="text-warn" title="Windows reports the CPU cannot run at full speed: heat, power or the cap is limiting it.">
          Held back to {Math.round(cpu.limitPercent!)}%
        </span>
      ) : (
        <span className="text-muted-foreground">Not held back</span>
      )}
    </div>
  );
}

export function Home({ status, settings, onChanged, onEditProfiles }: { status: StatusReport; settings: Settings; onChanged: () => void; onEditProfiles: () => void }) {
  const state = status.firmware.state;
  const [busy, setBusy] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);

  /** Runs one change, shows what went wrong if anything, and refreshes the numbers. */
  const run = async (what: string, action: () => Promise<string | null>) => {
    setBusy(what);
    setNote(null);
    try {
      setNote(await action());
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
      onChanged();
    }
  };

  if (!state) {
    return (
      <div className="space-y-3">
        <Card className="border-warn/30 flex items-start gap-2.5 px-3 py-2.5">
          <ShieldAlert className="text-warn mt-0.5 size-4 shrink-0" />
          <div>
            <div className="font-medium">Temperatures and fan are unavailable</div>
            <div className="text-muted-foreground mt-0.5 text-xs">
              {status.elevated ? status.firmware.error : "The agent is running without Administrator rights, so it cannot read the firmware."}
            </div>
          </div>
        </Card>
        {status.battery && (
          <section>
            <SectionTitle>Battery</SectionTitle>
            <BatteryHealth battery={status.battery} />
          </section>
        )}
        {settings.showMemory && <Memory status={status} onChanged={onChanged} />}
      </div>
    );
  }

  const profiles: Profile[] = [...builtInProfiles, ...settings.profiles];
  const cooling = currentCooling(status);
  const rule = status.autoBoost;

  return (
    <div className="space-y-3">
      {settings.showSensors && (
        <div className="flex gap-2">
          <Stat icon={<Cpu className="size-3.5" />} label="CPU" value={String(state.cpuTemperatureC)} unit="°C" tone={tempTone(state.cpuTemperatureC)} />
          <Stat icon={<MonitorCog className="size-3.5" />} label="GPU" value={String(state.gpuTemperatureC)} unit="°C" tone={tempTone(state.gpuTemperatureC)} />
          <Stat icon={<Fan className={cn("size-3.5", state.coolerBoost && "animate-spin")} />} label="Fan" value={state.fanRpm.toLocaleString()} unit="RPM" />
        </div>
      )}

      {!state.isVerifiedController && <Badge variant="destructive">Unverified firmware {state.controllerVersion}: changes are refused</Badge>}

      <section>
        <SectionTitle
          action={
            <button className="text-muted-foreground hover:text-foreground text-[11px] underline-offset-2 hover:underline" onClick={onEditProfiles}>
              Edit
            </button>
          }
        >
          Profiles
        </SectionTitle>
        <div role="radiogroup" aria-label="Profile" className="grid grid-cols-3 gap-2">
          {profiles.map((profile) => {
            const active = isActive(profile, status);
            return (
              <button
                key={profile.id}
                role="radio"
                aria-checked={active}
                disabled={busy !== null}
                title={describe(profile)}
                onClick={() => !active && void run(profile.id, () => applyProfile(profile, status, settings.pairWindowsPowerMode))}
                className={cn(
                  "bg-card focus-visible:ring-ring/50 rounded-xl border px-2.5 py-2 text-left shadow-sm transition-colors outline-none focus-visible:ring-[3px] disabled:opacity-60",
                  active ? "border-primary ring-primary/30 ring-1" : "hover:bg-accent/50",
                )}
              >
                <div className="flex items-center gap-1.5 font-medium">
                  <span className="truncate">{profile.name}</span>
                  {busy === profile.id && <LoaderCircle className="size-3 shrink-0 animate-spin" />}
                </div>
                <div className="text-muted-foreground mt-0.5 truncate text-[11px]">{describe(profile)}</div>
              </button>
            );
          })}
        </div>
      </section>

      <section>
        <SectionTitle>Performance</SectionTitle>
        <Segmented
          label="Performance mode"
          value={currentMode(status)}
          disabled={busy !== null}
          options={modeOptions}
          onChange={(mode) => void run("mode", () => applyMode(mode, status, settings.pairWindowsPowerMode))}
        />
      </section>

      <section>
        <SectionTitle>
          Cooling
          {state.coolerBoost && <span className="text-ok ml-2 normal-case">Cooler Boost on{rule?.active ? " · auto" : ""}</span>}
        </SectionTitle>
        <Segmented label="Cooling" value={cooling} disabled={busy !== null} options={coolingOptions} onChange={(next) => void run("cooling", () => applyCooling(next, status))} />
        {cooling === "auto" && rule && (
          <Card className="mt-2">
            <CoolingThresholds status={rule} onChanged={onChanged} />
          </Card>
        )}
      </section>

      {status.cpu && (
        <section>
          <SectionTitle>CPU</SectionTitle>
          <Segmented label="CPU limit" value={currentCpu(status)} disabled={busy !== null} options={cpuOptions} onChange={(cpu) => void run("cpu", () => applyCpu(cpu, status))} />
          <CpuMeter cpu={status.cpu} />
        </section>
      )}

      <section>
        <SectionTitle>Battery</SectionTitle>
        <Segmented
          label="Charge limit"
          value={currentCharge(status)}
          disabled={busy !== null}
          options={chargeOptions}
          onChange={(charge) => void run("charge", () => applyCharge(charge, status))}
        />
        <div className="text-muted-foreground mt-1.5 px-1 text-[11px]">
          {state.chargeLimitPercent == null
            ? "The charge limit is switched off in the firmware."
            : state.chargeLimitPercent >= 100
              ? "Charges to full. A lower limit helps the battery last longer if you work plugged in."
              : `Stops charging at ${state.chargeLimitPercent}%.`}
        </div>
        {status.battery && <BatteryHealth battery={status.battery} chargeLimitPercent={state.chargeLimitPercent} />}
      </section>

      {note && (
        <div role="status" className="text-warn text-[11px]">
          {note}
        </div>
      )}

      <GraphicsSection />


      {settings.showMemory && <Memory status={status} onChanged={onChanged} />}
    </div>
  );
}
