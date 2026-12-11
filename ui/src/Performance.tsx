import { Cpu, Fan, Gauge } from "lucide-react";
import { Card, Section, Segmented } from "@/components/ui";
import { CoolingThresholds } from "@/Cooling";
import { CpuSpeed } from "@/CpuSpeed";
import { FanCurve } from "@/FanCurve";
import { LiveGraphs } from "@/History";
import { FirmwareMissing, UnverifiedNotice } from "@/Home";
import { Diagnostics, type CoolingCheck, type DiagnosticsGroup, type LagDetective } from "@/LagReport";
import { TempAlertRow } from "@/Settings";
import type { Run } from "@/lib/controls";
import { applyCooling, applyCpu, applyMode, coolingOptions, cpuMessage, currentCooling, currentCpu, currentMode, modeOptions, optionLabel } from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { CpuStatus, StatusReport } from "@/lib/types";

/** Speed now against the base clock, or what is holding the CPU back. Read-only. */
function cpuAside(cpu: CpuStatus) {
  if (cpu.error) return null;
  if (cpu.maxStateAcPercent !== cpu.maxStateDcPercent) return `Plugged in ${cpu.maxStateAcPercent}%, battery ${cpu.maxStateDcPercent}%`;
  if (cpu.limitPercent != null && cpu.limitPercent < 100)
    return (
      <span className="text-warn" title="Windows reports the CPU cannot run at full speed: heat, power or the cap is limiting it.">
        Held back to {Math.round(cpu.limitPercent)}%
      </span>
    );
  const ghz = cpu.speedMhz != null ? `${(cpu.speedMhz / 1000).toFixed(1)} GHz now` : "Speed unknown";
  return <span className="tabular-nums">{cpu.baseMhz ? `${ghz} · base ${(cpu.baseMhz / 1000).toFixed(1)}` : ghz}</span>;
}

export interface DiagnosticsProps {
  lag: LagDetective;
  cooling: CoolingCheck;
  diagnostics: DiagnosticsGroup[];
  onDiagnostics: (open: DiagnosticsGroup[]) => void;
  onGames: () => void;
}

export function Performance({
  status,
  settings,
  onSettings,
  busy,
  run,
  onChanged,
  ...diag
}: { status: StatusReport; settings: Settings; onSettings: (patch: Partial<Settings>) => void; busy: string | null; run: Run; onChanged: () => void } & DiagnosticsProps) {
  const diagnostics = (
    <div className="grid grid-cols-2 items-start gap-3">
      <LiveGraphs />
      <div className="flex min-w-0 flex-col gap-3">
        <Diagnostics lag={diag.lag} cooling={diag.cooling} open={diag.diagnostics} onOpen={diag.onDiagnostics} onGames={diag.onGames} />
      </div>
    </div>
  );

  const state = status.firmware.state;
  // The lag detective reads Windows and the graphics card, so it stays usable without the firmware.
  if (!state)
    return (
      <>
        <FirmwareMissing status={status} />
        {diagnostics}
      </>
    );

  const cooling = currentCooling(status);
  const rule = status.autoBoost;

  return (
    <>
      <UnverifiedNotice status={status} />

      <div className="grid grid-cols-[340px_minmax(0,1fr)] xl:grid-cols-[400px_minmax(0,1fr)] gap-3">
        <div className="flex min-w-0 flex-col gap-3">
          <Section icon={<Gauge />} title="Mode" aside={settings.pairWindowsPowerMode ? "Windows power mode too" : "Firmware only"}>
            <Segmented
              label="Performance mode"
              value={currentMode(status)}
              disabled={busy !== null}
              options={modeOptions}
              onChange={(mode) => void run("mode", () => applyMode(mode, status, settings.pairWindowsPowerMode), `Mode set to ${optionLabel(modeOptions, mode)}`)}
            />
          </Section>
          <Section
            icon={<Fan />}
            title="Cooling"
            aside={state.coolerBoost ? <span className="text-ok">Cooler Boost on{rule?.active ? " · auto" : ""}</span> : cooling === "auto" && rule ? `Boost at ${rule.settings.onAtC} °C` : state.fanMode === "Advanced" ? "Fan follows a curve" : "Fans follow the firmware"}
          >
            <Segmented
              label="Cooling"
              value={cooling}
              disabled={busy !== null}
              options={coolingOptions}
              onChange={(next) => void run("cooling", () => applyCooling(next, status), `Cooling set to ${optionLabel(coolingOptions, next)}`)}
            />
            {cooling === "auto" && rule && (
              <div className="-mx-4 mt-3 -mb-4 border-t">
                <CoolingThresholds status={rule} onChanged={onChanged} />
              </div>
            )}
          </Section>
          {status.cpu && (
            <Section icon={<Cpu />} title="CPU speed" aside={cpuAside(status.cpu)}>
              <CpuSpeed
                label="CPU speed"
                value={currentCpu(status)}
                baseMhz={status.cpu.baseMhz}
                disabled={busy !== null}
                onChange={(cpu) => void run("cpu", () => applyCpu(cpu, status), cpuMessage(cpu))}
              />
              {status.cpu.error && <div className="text-warn mt-2 text-xs">{status.cpu.error}</div>}
            </Section>
          )}
          <Card>
            <TempAlertRow value={settings.tempAlert} onChange={(tempAlert) => onSettings({ tempAlert })} />
          </Card>
        </div>
        <FanCurve state={state} busy={busy} run={run} />
      </div>

      {diagnostics}
    </>
  );
}
