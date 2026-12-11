import { useEffect, useState } from "react";
import { Card } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";
import { cn } from "@/lib/utils";

interface GpuSwitchInfo {
  available: boolean;
  error: string | null;
  switchSupported: boolean;
  integratedSupported: boolean;
  discreteSupported: boolean;
  currentMode: number;
}

function Switch({ checked, onChange, label, disabled }: { checked: boolean; onChange: (value: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <button
      role="switch"
      aria-checked={checked}
      aria-label={label}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={cn(
        "focus-visible:ring-ring/50 relative inline-flex h-[18px] w-8 shrink-0 items-center rounded-full transition-colors outline-none focus-visible:ring-[3px] disabled:opacity-50",
        checked ? "bg-primary" : "bg-input",
      )}
    >
      <span className={cn("bg-background block size-3.5 rounded-full shadow transition-transform", checked ? "translate-x-4" : "translate-x-0.5")} />
    </button>
  );
}

function Choice<T extends string>({ value, onChange, options, label }: { value: T; onChange: (value: T) => void; options: [T, string][]; label: string }) {
  return (
    <div role="radiogroup" aria-label={label} className="bg-muted inline-flex shrink-0 items-center rounded-md p-[2px] text-[11px] font-medium">
      {options.map(([option, text]) => (
        <button
          key={option}
          role="radio"
          aria-checked={value === option}
          onClick={() => onChange(option)}
          className={cn(
            "focus-visible:ring-ring/50 rounded px-2 py-0.5 outline-none focus-visible:ring-[3px]",
            value === option ? "bg-background text-foreground dark:bg-input/60 shadow-sm" : "text-muted-foreground hover:text-foreground",
          )}
        >
          {text}
        </button>
      ))}
    </div>
  );
}

function Row({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  return (
    <div className="flex items-center gap-3 border-b px-3 py-2.5 last:border-b-0">
      <div className="min-w-0 flex-1">
        <div className="font-medium">{title}</div>
        {hint && <div className="text-muted-foreground mt-0.5 text-[11px]">{hint}</div>}
      </div>
      {children}
    </div>
  );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section>
      <h2 className="text-muted-foreground mb-1.5 px-1 text-[11px] font-medium tracking-wide uppercase">{title}</h2>
      <Card>{children}</Card>
    </section>
  );
}

// Only mode 0 has been identified on the laptop so far; other values are shown as numbers.
const gpuModes = ["MSHybrid (automatic switching)"];

export function SettingsView({
  settings,
  onChange,
  autostart,
  onAutostart,
  status,
}: {
  settings: Settings;
  onChange: (patch: Partial<Settings>) => void;
  autostart: boolean;
  onAutostart: (on: boolean) => Promise<string | null>;
  status: StatusReport | null;
}) {
  const [gpu, setGpu] = useState<GpuSwitchInfo | null>(null);
  const [autostartNote, setAutostartNote] = useState<string | null>(null);

  useEffect(() => {
    request<GpuSwitchInfo>("gpu-switch").then(setGpu, () => setGpu(null));
  }, []);

  const firmware = status?.firmware.state;

  return (
    <div className="min-h-0 flex-1 space-y-4 overflow-y-auto px-3 pb-3">
      <Section title="Behavior">
        <Row title="Start with Windows" hint="Show the tray icon when you sign in.">
          <Switch
            label="Start with Windows"
            checked={autostart}
            onChange={async (on) => setAutostartNote(await onAutostart(on))}
          />
        </Row>
        {autostartNote && <div className="text-warn border-b px-3 py-2 text-[11px]">{autostartNote}</div>}
        <Row title="Keep panel open" hint="Do not hide the panel when you click another window.">
          <Switch label="Keep panel open" checked={settings.keepOpen} onChange={(keepOpen) => onChange({ keepOpen })} />
        </Row>
        <Row title="Ask before stopping" hint="Confirm before an app or service is stopped.">
          <Switch label="Ask before stopping" checked={settings.confirmStop} onChange={(confirmStop) => onChange({ confirmStop })} />
        </Row>
        <Row title="Update speed" hint="Slow uses less power; numbers refresh less often.">
          <Choice
            label="Update speed"
            value={settings.refresh}
            onChange={(refresh) => onChange({ refresh })}
            options={[
              ["normal", "Normal"],
              ["slow", "Slow"],
            ]}
          />
        </Row>
      </Section>

      <Section title="Features">
        <Row title="Set Windows power mode with each mode" hint="Extreme: Best performance. Balanced: Balanced. Silent: Best power efficiency.">
          <Switch
            label="Set Windows power mode with each mode"
            checked={settings.pairWindowsPowerMode}
            onChange={(pairWindowsPowerMode) => onChange({ pairWindowsPowerMode })}
          />
        </Row>
        <Row title="Temperatures and modes" hint="CPU, GPU, fan, mode selector and Cooler Boost.">
          <Switch label="Show temperatures and modes" checked={settings.showSensors} onChange={(showSensors) => onChange({ showSensors })} />
        </Row>
        <Row title="Memory" hint="Memory bar and Free RAM.">
          <Switch label="Show memory" checked={settings.showMemory} onChange={(showMemory) => onChange({ showMemory })} />
        </Row>
        <Row title="Show protected apps" hint="Windows and security components. They can never be stopped.">
          <Switch label="Show protected apps" checked={settings.showProtected} onChange={(showProtected) => onChange({ showProtected })} />
        </Row>
      </Section>

      <Section title="Appearance">
        <Row title="Theme">
          <Choice
            label="Theme"
            value={settings.theme}
            onChange={(theme) => onChange({ theme })}
            options={[
              ["dark", "Dark"],
              ["light", "Light"],
              ["system", "System"],
            ]}
          />
        </Row>
      </Section>

      <Section title="About">
        <Row title="Control Deck">
          <span className="text-muted-foreground tabular-nums">{status?.agentVersion ?? "agent offline"}</span>
        </Row>
        <Row title="Firmware">
          <span className="text-muted-foreground select-text">
            {firmware ? `${firmware.controllerVersion}${firmware.isVerifiedController ? "" : " (unverified)"}` : "not available"}
          </span>
        </Row>
        <Row
          title="Graphics mode"
          hint={
            gpu?.available
              ? `Read from the BIOS. Integrated only: ${gpu.integratedSupported ? "supported" : "not supported"}. Discrete only: ${gpu.discreteSupported ? "supported" : "not supported"}.`
              : (gpu?.error ?? undefined)
          }
        >
          <span className="text-muted-foreground max-w-36 text-right">
            {gpu?.available ? (gpuModes[gpu.currentMode] ?? `Mode ${gpu.currentMode}`) : "not available"}
          </span>
        </Row>
      </Section>
    </div>
  );
}
