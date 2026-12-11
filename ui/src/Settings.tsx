import { useState } from "react";
import { Card, SectionTitle, Segmented, Switch } from "@/components/ui";
import { ProfilesEditor } from "@/Profiles";
import { UpdatesSection } from "@/Updates";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";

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
      <SectionTitle>{title}</SectionTitle>
      <Card>{children}</Card>
    </section>
  );
}

/** Things set once and left alone. Everyday controls live on the Home screen. */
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
  const [autostartNote, setAutostartNote] = useState<string | null>(null);
  const firmware = status?.firmware.state;

  return (
    <div className="enter min-h-0 flex-1 space-y-4 overflow-y-auto px-3 pb-3">
      <ProfilesEditor profiles={settings.profiles} onChange={(profiles) => onChange({ profiles })} />

      <Section title="Panel">
        <Row title="Start with Windows" hint="Show the tray icon when you sign in.">
          <Switch label="Start with Windows" checked={autostart} onChange={async (on) => setAutostartNote(await onAutostart(on))} />
        </Row>
        {autostartNote && <div className="text-warn border-b px-3 py-2 text-[11px]">{autostartNote}</div>}
        <Row title="Keep panel open" hint="Do not hide the panel when you click another window.">
          <Switch label="Keep panel open" checked={settings.keepOpen} onChange={(keepOpen) => onChange({ keepOpen })} />
        </Row>
        <Row title="Theme">
          <div className="w-44">
            <Segmented
              label="Theme"
              value={settings.theme}
              onChange={(theme) => onChange({ theme })}
              options={[
                { value: "dark", label: "Dark" },
                { value: "light", label: "Light" },
                { value: "system", label: "System" },
              ]}
            />
          </div>
        </Row>
        <Row title="Update speed" hint="Slow uses less power; numbers refresh less often.">
          <div className="w-32">
            <Segmented
              label="Update speed"
              value={settings.refresh}
              onChange={(refresh) => onChange({ refresh })}
              options={[
                { value: "normal", label: "Normal" },
                { value: "slow", label: "Slow" },
              ]}
            />
          </div>
        </Row>
      </Section>

      <Section title="Home screen">
        <Row title="Temperatures" hint="CPU, GPU and fan speed.">
          <Switch label="Show temperatures" checked={settings.showSensors} onChange={(showSensors) => onChange({ showSensors })} />
        </Row>
        <Row title="Memory" hint="Memory bar and Free RAM.">
          <Switch label="Show memory" checked={settings.showMemory} onChange={(showMemory) => onChange({ showMemory })} />
        </Row>
      </Section>

      <Section title="Behavior">
        <Row title="Set Windows power mode with each mode" hint="Extreme: Best performance. Balanced: Balanced. Silent: Best power efficiency.">
          <Switch label="Set Windows power mode with each mode" checked={settings.pairWindowsPowerMode} onChange={(pairWindowsPowerMode) => onChange({ pairWindowsPowerMode })} />
        </Row>
        <Row title="Ask before stopping" hint="Confirm before an app or service is stopped.">
          <Switch label="Ask before stopping" checked={settings.confirmStop} onChange={(confirmStop) => onChange({ confirmStop })} />
        </Row>
        <Row title="Show protected apps" hint="Windows and security components. They can never be stopped.">
          <Switch label="Show protected apps" checked={settings.showProtected} onChange={(showProtected) => onChange({ showProtected })} />
        </Row>
      </Section>

      <UpdatesSection />

      <Section title="About">
        <Row title="Background service">
          <span className="text-muted-foreground tabular-nums">{status?.agentVersion ?? "offline"}</span>
        </Row>
        <Row title="Firmware">
          <span className="text-muted-foreground select-text">
            {firmware ? `${firmware.controllerVersion}${firmware.isVerifiedController ? "" : " (unverified)"}` : "not available"}
          </span>
        </Row>
      </Section>
    </div>
  );
}
