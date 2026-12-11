import { BatteryCharging, Gauge, House, LayoutGrid, RefreshCw, SlidersHorizontal } from "lucide-react";
import { useCallback, useEffect, useRef, useState } from "react";
import { AppsView, type ListTab } from "@/Apps";
import { Home } from "@/Home";
import { GameModeBadge, useGameModeStatus } from "@/GameMode";
import { useCoolingCheck, useLagDetective, type DiagnosticsGroup } from "@/LagReport";
import { Performance } from "@/Performance";
import { usePowerSourceStatus } from "@/PowerSource";
import { BatteryView } from "@/Power";
import { SettingsView, type SettingsGroup } from "@/Settings";
import { ProfileChips, RecordingBadge, RunningBadges, StatusStrip } from "@/StatusStrip";
import { Splash, StatusSkeleton } from "@/Loading";
import { Badge, Button, Card, NavBar } from "@/components/ui";
import { batteryNow, useBattery } from "@/lib/battery";
import { announceReady, isHosted, onHostEvent, request } from "@/lib/bridge";
import { useControls } from "@/lib/controls";
import { NotifyProvider, useNotify } from "@/lib/notify";
import { applyTheme, defaultSettings, intervals, loadSettings, saveSettings, type Settings } from "@/lib/settings";
import type { AppInfo, ServiceInfo, StatusReport } from "@/lib/types";
import { cn } from "@/lib/utils";

type View = "home" | "performance" | "battery" | "apps" | "settings";

/** Polls a host command on an interval and keeps the last good value. */
function usePolled<T>(command: string, intervalMs: number, enabled = true) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setData(await request<T>(command));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [command]);

  useEffect(() => {
    if (!enabled) return;
    void load();
    const timer = setInterval(() => void load(), intervalMs);
    return () => clearInterval(timer);
  }, [load, intervalMs, enabled]);

  return { data, error, reload: load };
}

export default function App() {
  return (
    <div className="relative flex h-full flex-col">
      <NotifyProvider>
        <Deck />
      </NotifyProvider>
    </div>
  );
}

function Deck() {
  const [view, setView] = useState<View>("home");
  const [listTab, setListTab] = useState<ListTab>("apps");
  const [query, setQuery] = useState("");
  const [openGroups, setOpenGroups] = useState<SettingsGroup[]>([]);
  const [diagnostics, setDiagnostics] = useState<DiagnosticsGroup[]>([]);
  const [settings, setSettings] = useState<Settings>(defaultSettings);
  const [autostart, setAutostart] = useState(true);
  const latestSettings = useRef<Settings>(defaultSettings);
  const notify = useNotify();

  // The tray app watches the CPU temperature; while the panel is open its warning shows here.
  useEffect(() => onHostEvent("temp-alert", (message) => notify(message, "warn")), [notify]);

  useEffect(() => announceReady(), []);

  useEffect(() => {
    void loadSettings().then((loaded) => {
      latestSettings.current = loaded.settings;
      setSettings(loaded.settings);
      setAutostart(loaded.autostart);
    });
  }, []);

  useEffect(() => {
    applyTheme(settings.theme);
    if (settings.theme !== "system") return;
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const update = () => applyTheme("system");
    media.addEventListener("change", update);
    return () => media.removeEventListener("change", update);
  }, [settings.theme]);

  const changeSettings = (patch: Partial<Settings>) => {
    // Built from the latest saved value, so two quick changes cannot overwrite each other.
    const next = { ...latestSettings.current, ...patch };
    latestSettings.current = next;
    setSettings(next);
    void saveSettings(next);
  };

  const changeAutostart = async (on: boolean): Promise<string | null> => {
    try {
      const result = await request<{ applied: boolean; message: string }>("autostart", on ? "on" : "off");
      if (result.applied) setAutostart(on);
      return result.applied ? null : result.message;
    } catch (e) {
      return e instanceof Error ? e.message : String(e);
    }
  };

  const every = intervals(settings.refresh);
  const status = usePolled<StatusReport>("status", every.status);
  const apps = usePolled<AppInfo[]>("apps", every.apps);
  const services = usePolled<ServiceInfo[]>("services", every.services, view === "apps" && listTab === "services");
  const browserBattery = useBattery();
  const lag = useLagDetective();
  const cooling = useCoolingCheck();
  const gameMode = useGameModeStatus();
  usePowerSourceStatus();

  const reloadStatus = status.reload;
  const reloadApps = apps.reload;
  const reloadServices = services.reload;
  const refresh = useCallback(() => {
    void reloadStatus();
    void reloadApps();
    void reloadServices();
  }, [reloadStatus, reloadApps, reloadServices]);

  const [refreshing, setRefreshing] = useState(false);
  const refreshByHand = async () => {
    if (refreshing) return;
    setRefreshing(true);
    // The data is shown as soon as it arrives; only the icon keeps turning for one full spin.
    await Promise.all([reloadStatus(), reloadApps(), reloadServices(), new Promise((done) => setTimeout(done, 500))]);
    setRefreshing(false);
  };

  const { busy, run } = useControls(refresh);
  const openGroup = (group: SettingsGroup) => {
    setOpenGroups((open) => (open.includes(group) ? open : [...open, group]));
    setView("settings");
  };
  const editProfiles = () => openGroup("profiles");
  const openLag = () => {
    setDiagnostics((open) => (open.includes("lag") ? open : [...open, "lag"]));
    setView("performance");
    // The section sits at the end of the tab: bring it into sight once the tab has drawn.
    setTimeout(() => document.getElementById("lag-detective")?.scrollIntoView({ block: "start", behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth" }), 60);
  };

  const battery = batteryNow(status.data, browserBattery);
  const started = status.data !== null || status.error !== null;
  const firmware = status.data?.firmware.state;

  /** Home, Performance and Battery need the status report; until it comes they show its outline. */
  const needsStatus = (render: (report: StatusReport) => React.ReactNode) =>
    status.data ? (
      render(status.data)
    ) : status.error ? (
      <Card className="text-muted-foreground shrink-0 px-3 py-6 text-center text-xs">Cannot reach the agent: {status.error}</Card>
    ) : (
      <StatusSkeleton memory={settings.showMemory} />
    );

  return (
    <>
      <Splash done={started} />
      <header className="flex shrink-0 items-center gap-2 px-3 pt-2.5 pb-2">
        <span className="bg-foreground text-background flex size-6 shrink-0 items-center justify-center rounded-md" aria-hidden>
          <Gauge className="size-3.5" strokeWidth={2.25} />
        </span>
        <h1 className="text-sm font-semibold">Control Deck</h1>
        {!isHosted && <Badge variant="warn">Sample data</Badge>}
        {status.error && <Badge variant="destructive">Agent offline</Badge>}
        <div className="flex-1" />
        <Button aria-label="Refresh" aria-busy={refreshing} onClick={() => void refreshByHand()} className="text-muted-foreground size-8 px-0">
          <RefreshCw className={cn("size-3.5", refreshing && "animate-spin")} />
        </Button>
      </header>

      <div className="flex shrink-0 flex-col gap-2.5 pb-2.5">
        {settings.showSensors && <StatusStrip status={status.data} battery={battery} onOpen={setView} />}
        <RunningBadges>
          <RecordingBadge lag={lag} onOpen={openLag} />
          <GameModeBadge status={gameMode} onOpen={() => openGroup("games")} />
        </RunningBadges>
        {status.data && firmware && <ProfileChips status={status.data} settings={settings} busy={busy} run={run} onEdit={editProfiles} />}
      </div>

      <main
        id={`view-${view}`}
        role="tabpanel"
        aria-labelledby={`tab-${view}`}
        key={view}
        className={cn("enter flex min-h-0 flex-1 flex-col gap-2.5 px-3 pt-0.5 pb-3", view !== "apps" && "overflow-y-auto")}
      >
        {view === "home" && needsStatus((report) => <Home status={report} settings={settings} gameMode={gameMode} onChanged={refresh} onOpen={setView} onPowerSource={() => openGroup("power")} />)}
        {view === "performance" && needsStatus((report) => (
            <Performance
              status={report}
              settings={settings}
              busy={busy}
              run={run}
              onChanged={refresh}
              lag={lag}
              cooling={cooling}
              diagnostics={diagnostics}
              onDiagnostics={setDiagnostics}
              onGames={() => openGroup("games")}
            />
          ))}
        {view === "battery" && needsStatus((report) => <BatteryView status={report} battery={battery} browser={browserBattery} busy={busy} run={run} />)}
        {view === "apps" && (
          <AppsView apps={apps.data} services={services.data} tab={listTab} onTab={setListTab} query={query} onQuery={setQuery} settings={settings} onChanged={refresh} />
        )}
        {view === "settings" && (
          <SettingsView
            settings={settings}
            onChange={changeSettings}
            autostart={autostart}
            onAutostart={changeAutostart}
            status={status.data}
            open={openGroups}
            onOpen={setOpenGroups}
            lag={lag}
          />
        )}
      </main>

      <NavBar
        value={view}
        onChange={setView}
        items={[
          { value: "home", label: "Home", icon: <House /> },
          { value: "performance", label: "Performance", icon: <Gauge /> },
          { value: "battery", label: "Battery", icon: <BatteryCharging /> },
          { value: "apps", label: "Apps", icon: <LayoutGrid />, count: apps.data?.length },
          { value: "settings", label: "Settings", icon: <SlidersHorizontal /> },
        ]}
      />
    </>
  );
}
