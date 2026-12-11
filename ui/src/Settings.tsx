import { useState } from "react";
import { Info, Keyboard, RefreshCw, SlidersHorizontal, SunMedium, UserRound } from "lucide-react";
import { AboutBody } from "@/About";
import { NavButton, Section, Segmented, Switch } from "@/components/ui";
import { FnKeysSettingsBlock } from "@/FnKeys";
import { ProfilesEditor } from "@/Profiles";
import { ScreenColourBlock } from "@/Screen";
import { StorageSection } from "@/Storage";
import { UpdatesBody, type Updates } from "@/Updates";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";

export type SettingsGroup = "general" | "profiles" | "fnkeys" | "screen" | "updates" | "about";

function Row({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  return (
    <div className="flex items-center gap-3 border-b px-4 py-2.5 last:border-b-0">
      <div className="min-w-0 flex-1">
        <div className="font-medium">{title}</div>
        {hint && <div className="text-muted-foreground mt-0.5 text-xs">{hint}</div>}
      </div>
      {children}
    </div>
  );
}

const alertLimits = [85, 90, 95, 100];

/** The temperature alert: a change message here, or a Windows notification while another window is in use. Shown on the Performance page. */
export function TempAlertRow({ value, onChange }: { value: Settings["tempAlert"]; onChange: (value: Settings["tempAlert"]) => void }) {
  return (
    <div className="border-b px-4 py-2.5 last:border-b-0">
      <div className="flex items-center gap-3">
        <div className="min-w-0 flex-1">
          <div className="font-medium">Warn when the CPU runs hot</div>
          <div className="text-muted-foreground mt-0.5 text-xs">
            After a minute above the limit. At most once every 10 minutes, as a Windows notification while you use another window.
          </div>
        </div>
        <Switch label="Warn when the CPU runs hot" checked={value.enabled} onChange={(enabled) => onChange({ ...value, enabled })} />
      </div>
      {value.enabled && (
        <div className="mt-2.5">
          <Segmented
            label="CPU limit"
            value={String(value.limitC)}
            onChange={(limit) => onChange({ ...value, limitC: Number(limit) })}
            options={alertLimits.map((c) => ({ value: String(c), label: `${c} °C` }))}
          />
        </div>
      )}
    </div>
  );
}

const groups: { value: SettingsGroup; label: string; icon: React.ReactNode }[] = [
  { value: "general", label: "General", icon: <SlidersHorizontal /> },
  { value: "profiles", label: "Profiles", icon: <UserRound /> },
  { value: "fnkeys", label: "Fn keys", icon: <Keyboard /> },
  { value: "screen", label: "Screen", icon: <SunMedium /> },
  { value: "updates", label: "Updates", icon: <RefreshCw /> },
  { value: "about", label: "This laptop", icon: <Info /> },
];

function GeneralBody({
  settings,
  onChange,
  autostart,
  onAutostart,
}: {
  settings: Settings;
  onChange: (patch: Partial<Settings>) => void;
  autostart: boolean;
  onAutostart: (on: boolean) => Promise<string | null>;
}) {
  const [note, setNote] = useState<string | null>(null);
  return (
    <>
      <Row title="Start with Windows" hint="Show the tray icon when you sign in. Closing the window also leaves it there.">
        <Switch label="Start with Windows" checked={autostart} onChange={async (on) => setNote(await onAutostart(on))} />
      </Row>
      {note && <div className="text-warn border-b px-4 py-2 text-xs">{note}</div>}
      <Row title="Theme">
        <div className="w-56">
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
        <div className="w-40">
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
      <Row title="Set Windows power mode with each mode" hint="Extreme: Best performance. Balanced: Balanced. Super Battery: Best power efficiency.">
        <Switch label="Set Windows power mode with each mode" checked={settings.pairWindowsPowerMode} onChange={(pairWindowsPowerMode) => onChange({ pairWindowsPowerMode })} />
      </Row>
      <Row title="Ask before stopping" hint="Confirm before an app or service is stopped.">
        <Switch label="Ask before stopping" checked={settings.confirmStop} onChange={(confirmStop) => onChange({ confirmStop })} />
      </Row>
      <Row title="Show protected apps" hint="Windows and security components. They can never be stopped.">
        <Switch label="Show protected apps" checked={settings.showProtected} onChange={(showProtected) => onChange({ showProtected })} />
      </Row>
      <Row title="Show memory on Home" hint="The memory bar and the Free RAM button.">
        <Switch label="Show memory on Home" checked={settings.showMemory} onChange={(showMemory) => onChange({ showMemory })} />
      </Row>
    </>
  );
}

/** Things set once and left alone: the groups on the left, the chosen one on the right. Everyday controls live on the other pages. */
export function SettingsView({
  settings,
  onChange,
  autostart,
  onAutostart,
  status,
  group,
  onGroup,
  updates,
}: {
  settings: Settings;
  onChange: (patch: Partial<Settings>) => void;
  autostart: boolean;
  onAutostart: (on: boolean) => Promise<string | null>;
  status: StatusReport | null;
  group: SettingsGroup;
  onGroup: (group: SettingsGroup) => void;
  updates: Updates;
}) {
  const current = groups.find((g) => g.value === group) ?? groups[0];
  const body = {
    general: () => <GeneralBody settings={settings} onChange={onChange} autostart={autostart} onAutostart={onAutostart} />,
    profiles: () => <ProfilesEditor profiles={settings.profiles} onChange={(profiles) => onChange({ profiles })} />,
    fnkeys: () => <FnKeysSettingsBlock value={settings.fnKeys} onChange={(fnKeys) => onChange({ fnKeys })} />,
    screen: () => <ScreenColourBlock value={settings.screenColour} onChange={(screenColour) => onChange({ screenColour })} />,
    updates: () => <UpdatesBody updates={updates} />,
    about: () => <AboutBody status={status} />,
  }[current.value];

  return (
    <div className="grid grid-cols-[190px_minmax(0,760px)] items-start gap-5">
      <nav aria-label="Settings" className="sticky top-0 flex flex-col gap-0.5">
        {groups.map((g) => (
          <NavButton key={g.value} item={{ ...g, note: g.value === "updates" && updates.status?.available ? "New" : undefined }} active={g.value === current.value} onClick={onGroup} />
        ))}
      </nav>
      <div key={current.value} className="enter flex min-w-0 flex-col gap-3">
        {current.value === "about" && <StorageSection />}
        <Section icon={current.icon} title={current.value === "about" ? "Details" : current.label} flush>
          <div className="border-t">{body()}</div>
        </Section>
      </div>
    </div>
  );
}
