import { useState } from "react";
import { Gamepad2, Info, Keyboard, LayoutDashboard, MonitorCog, PlugZap, RefreshCw, SlidersHorizontal, UserRound } from "lucide-react";
import { Collapsible, Segmented, Switch } from "@/components/ui";
import { FnKeysSettingsBlock, fnKeysSummary } from "@/FnKeys";
import { defaultTempAlert } from "@/lib/settings";
import { GameModeSettingsBlock, GamePickers, gamesGroupSummary } from "@/GameMode";
import { GamesList } from "@/Games";
import type { LagDetective } from "@/LagReport";
import { PowerSourceSettingsBlock, powerSourceSummary } from "@/PowerSource";
import { ProfilesEditor } from "@/Profiles";
import { UpdatesBody, updatesSummary, useUpdates } from "@/Updates";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";

export type SettingsGroup = "profiles" | "games" | "power" | "fnkeys" | "panel" | "home" | "behavior" | "updates" | "about";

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

const alertLimits = [85, 90, 95, 100];

/** The temperature alert: a change message here, or a Windows notification while the panel is closed. */
function TempAlertRow({ value, onChange }: { value: Settings["tempAlert"]; onChange: (value: Settings["tempAlert"]) => void }) {
  return (
    <div className="border-b px-3 py-2.5 last:border-b-0">
      <div className="flex items-center gap-3">
        <div className="min-w-0 flex-1">
          <div className="font-medium">Warn when the CPU runs hot</div>
          <div className="text-muted-foreground mt-0.5 text-[11px]">
            After a minute above the limit. At most once every 10 minutes, as a Windows notification while the panel is closed.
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

const themeName = { dark: "Dark", light: "Light", system: "System" } as const;

/** Things set once and left alone, in groups that fold away. Everyday controls live on the other tabs. */
export function SettingsView({
  settings,
  onChange,
  autostart,
  onAutostart,
  status,
  open,
  onOpen,
  lag,
}: {
  settings: Settings;
  onChange: (patch: Partial<Settings>) => void;
  autostart: boolean;
  onAutostart: (on: boolean) => Promise<string | null>;
  status: StatusReport | null;
  open: SettingsGroup[];
  onOpen: (open: SettingsGroup[]) => void;
  lag: LagDetective;
}) {
  const [autostartNote, setAutostartNote] = useState<string | null>(null);
  const updates = useUpdates();
  const firmware = status?.firmware.state;
  const own = settings.profiles.length;
  const shown = [settings.showSensors && "Status strip", settings.showMemory && "Memory"].filter(Boolean);

  const group = (id: SettingsGroup) => ({
    open: open.includes(id),
    onToggle: () => onOpen(open.includes(id) ? open.filter((g) => g !== id) : [...open, id]),
  });

  return (
    <>
      <Collapsible icon={<UserRound />} title="Profiles" summary={`3 built in${own ? `, ${own} of your own` : ""}`} {...group("profiles")}>
        <ProfilesEditor profiles={settings.profiles} onChange={(profiles) => onChange({ profiles })} />
      </Collapsible>

      <Collapsible icon={<Gamepad2 />} title="Games" summary={gamesGroupSummary(lag, settings.gameMode)} {...group("games")}>
        <GamesList lag={lag} more={<GamePickers lag={lag} />} />
        <GameModeSettingsBlock value={settings.gameMode} profiles={settings.profiles} onChange={(gameMode) => onChange({ gameMode })} lag={lag} />
      </Collapsible>

      <Collapsible icon={<PlugZap />} title="Power source" summary={powerSourceSummary(settings.powerSource, settings.profiles)} {...group("power")}>
        <PowerSourceSettingsBlock value={settings.powerSource} profiles={settings.profiles} onChange={(powerSource) => onChange({ powerSource })} />
      </Collapsible>

      <Collapsible icon={<Keyboard />} title="Fn keys" summary={fnKeysSummary(settings.fnKeys)} {...group("fnkeys")}>
        {open.includes("fnkeys") && <FnKeysSettingsBlock value={settings.fnKeys} onChange={(fnKeys) => onChange({ fnKeys })} />}
      </Collapsible>

      <Collapsible
        icon={<MonitorCog />}
        title="Panel"
        summary={`${autostart ? "Starts with Windows" : "Starts by hand"} · ${themeName[settings.theme]} theme · ${settings.refresh === "slow" ? "slow" : "normal"} updates`}
        {...group("panel")}
      >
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
      </Collapsible>

      <Collapsible
        icon={<LayoutDashboard />}
        title="Status and memory"
        summary={shown.length ? `${shown.join(" and ")} shown` : "Both hidden"}
        {...group("home")}
      >
        <Row title="Status strip" hint="CPU and GPU temperature, fan, speed and battery, at the top of every tab.">
          <Switch label="Show status strip" checked={settings.showSensors} onChange={(showSensors) => onChange({ showSensors })} />
        </Row>
        <Row title="Memory" hint="Memory bar and Free RAM on Home.">
          <Switch label="Show memory" checked={settings.showMemory} onChange={(showMemory) => onChange({ showMemory })} />
        </Row>
      </Collapsible>

      <Collapsible icon={<SlidersHorizontal />} title="Behavior" summary="Windows power mode, stopping apps" {...group("behavior")}>
        <Row title="Set Windows power mode with each mode" hint="Extreme: Best performance. Balanced: Balanced. Silent: Best power efficiency.">
          <Switch label="Set Windows power mode with each mode" checked={settings.pairWindowsPowerMode} onChange={(pairWindowsPowerMode) => onChange({ pairWindowsPowerMode })} />
        </Row>
        <Row title="Ask before stopping" hint="Confirm before an app or service is stopped.">
          <Switch label="Ask before stopping" checked={settings.confirmStop} onChange={(confirmStop) => onChange({ confirmStop })} />
        </Row>
        <Row title="Show protected apps" hint="Windows and security components. They can never be stopped.">
          <Switch label="Show protected apps" checked={settings.showProtected} onChange={(showProtected) => onChange({ showProtected })} />
        </Row>
        <TempAlertRow value={settings.tempAlert ?? defaultTempAlert} onChange={(tempAlert) => onChange({ tempAlert })} />
      </Collapsible>

      <Collapsible icon={<RefreshCw />} title="Updates" summary={updatesSummary(updates)} {...group("updates")}>
        <UpdatesBody updates={updates} />
      </Collapsible>

      <Collapsible icon={<Info />} title="About" summary={`Background service ${status?.agentVersion ?? "offline"}`} {...group("about")}>
        <Row title="Background service">
          <span className="text-muted-foreground tabular-nums">{status?.agentVersion ?? "offline"}</span>
        </Row>
        <Row title="Firmware">
          <span className="text-muted-foreground select-text">
            {firmware ? `${firmware.controllerVersion}${firmware.isVerifiedController ? "" : " (unverified)"}` : "not available"}
          </span>
        </Row>
      </Collapsible>
    </>
  );
}
