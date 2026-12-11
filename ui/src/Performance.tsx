import { Cpu, Fan, Gauge } from "lucide-react";
import { Section, Segmented } from "@/components/ui";
import { CoolingThresholds } from "@/Cooling";
import { CpuSpeed } from "@/CpuSpeed";
import { FirmwareMissing, UnverifiedNotice } from "@/Home";
import { CoolingHealth, LagSection } from "@/LagReport";
import type { Run } from "@/lib/controls";
import { applyCooling, applyCpu, applyMode, coolingOptions, cpuChoiceOptions, currentCooling, currentCpu, currentMode, isClock, modeOptions } from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { CpuStatus, StatusReport } from "@/lib/types";

const name = (options: { value: string; label: string }[], value: string) => options.find((o) => o.value === value)?.label ?? value;

/** Speed now, and whether something is holding the CPU back. Read-only. */
function CpuMeter({ cpu }: { cpu: CpuStatus }) {
  if (cpu.error) return <div className="text-muted-foreground mt-2 text-[11px]">{cpu.error}</div>;
  const ghz = cpu.speedMhz != null ? (cpu.speedMhz / 1000).toFixed(1) : null;
  return (
    <div className="text-muted-foreground mt-2 text-[11px] tabular-nums">
      {ghz ? `${ghz} GHz now` : "Speed unknown"}
      {cpu.baseMhz ? ` · base ${(cpu.baseMhz / 1000).toFixed(1)} GHz` : ""}
    </div>
  );
}

function cpuAside(cpu: CpuStatus) {
  if (cpu.error) return null;
  if (cpu.maxStateAcPercent !== cpu.maxStateDcPercent) return `Plugged in ${cpu.maxStateAcPercent}%, battery ${cpu.maxStateDcPercent}%`;
  if (cpu.limitPercent != null && cpu.limitPercent < 100)
    return (
      <span className="text-warn" title="Windows reports the CPU cannot run at full speed: heat, power or the cap is limiting it.">
        Held back to {Math.round(cpu.limitPercent)}%
      </span>
    );
  return "Not held back";
}

export function Performance({ status, settings, busy, run, onChanged }: { status: StatusReport; settings: Settings; busy: string | null; run: Run; onChanged: () => void }) {
  const state = status.firmware.state;
  // The lag detective reads Windows and the graphics card, so it stays usable without the firmware.
  if (!state)
    return (
      <>
        <FirmwareMissing status={status} />
        <LagSection />
        <CoolingHealth />
      </>
    );

  const cooling = currentCooling(status);
  const rule = status.autoBoost;

  return (
    <>
      <UnverifiedNotice status={status} />

      <Section icon={<Gauge />} title="Mode" aside={settings.pairWindowsPowerMode ? "Sets the Windows power mode too" : "Firmware only"}>
        <Segmented
          label="Performance mode"
          value={currentMode(status)}
          disabled={busy !== null}
          options={modeOptions}
          onChange={(mode) => void run("mode", () => applyMode(mode, status, settings.pairWindowsPowerMode), `Mode set to ${name(modeOptions, mode)}`)}
        />
      </Section>

      <Section
        icon={<Fan />}
        title="Cooling"
        aside={state.coolerBoost ? <span className="text-ok">Cooler Boost on{rule?.active ? " · auto" : ""}</span> : cooling === "auto" && rule ? `Boost at ${rule.settings.onAtC} °C` : "Fans follow the firmware"}
      >
        <Segmented
          label="Cooling"
          value={cooling}
          disabled={busy !== null}
          options={coolingOptions}
          onChange={(next) => void run("cooling", () => applyCooling(next, status), `Cooling set to ${name(coolingOptions, next)}`)}
        />
        {cooling === "auto" && rule && (
          <div className="-mx-3 mt-3 -mb-3 border-t">
            <CoolingThresholds status={rule} onChanged={onChanged} />
          </div>
        )}
      </Section>

      {status.cpu && (
        <Section icon={<Cpu />} title="CPU limit" aside={cpuAside(status.cpu)}>
          <CpuSpeed
            label="CPU"
            value={currentCpu(status)}
            disabled={busy !== null}
            onChange={(cpu) => void run("cpu", () => applyCpu(cpu, status), isClock(cpu) ? `CPU capped at ${name(cpuChoiceOptions, cpu)}` : `CPU limit set to ${name(cpuChoiceOptions, cpu)}`)}
          />
          <CpuMeter cpu={status.cpu} />
        </Section>
      )}

      <LagSection />
      <CoolingHealth />
    </>
  );
}
