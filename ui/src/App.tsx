import { BatteryCharging, Gamepad2, Gauge, House, LayoutGrid, RefreshCw, SlidersHorizontal } from "lucide-react";
import { useCallback, useEffect, useRef, useState } from "react";
import { AppsView, type ListTab } from "@/Apps";
import { GameModeBadge, useGameModeStatus } from "@/GameMode";
import { GamesView } from "@/Games";
import { ProfilePicker, RecordingBadge, RunningBadges } from "@/Header";
import { Home } from "@/Home";
import { useCoolingCheck, useLagDetective, type DiagnosticsGroup } from "@/LagReport";
import { Splash, StatusSkeleton } from "@/Loading";
import { Performance } from "@/Performance";
import { BatteryView } from "@/Power";
import { usePowerSourceStatus } from "@/PowerSource";
import { SettingsView, type SettingsGroup } from "@/Settings";
import { useUpdates } from "@/Updates";
import { Badge, Button, Card, NavButton, type NavItem } from "@/components/ui";
import { batteryNow, useBattery } from "@/lib/battery";
import { useGameInfo } from "@/lib/games";
import { announceReady, isHosted, onHostEvent, request } from "@/lib/bridge";
import { useControls } from "@/lib/controls";
import { NotifyProvider, useNotify } from "@/lib/notify";
import { applyTheme, defaultSettings, intervals, loadSettings, saveSettings, type Settings } from "@/lib/settings";
import type { AppInfo, ServiceInfo, StatusReport, View } from "@/lib/types";
import { cn } from "@/lib/utils";

const titles: Record<View, string> = {
  home: "Home",
  performance: "Performance",
  battery: "Battery and graphics",
  games: "Games",
  apps: "Apps",
  settings: "Settings",
};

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
    <div className="relative flex h-full">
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
  const [group, setGroup] = useState<SettingsGroup>("general");
  const [diagnostics, setDiagnostics] = useState<DiagnosticsGroup[]>([]);
  const [settings, setSettings] = useState<Settings>(defaultSettings);
  const [autostart, setAutostart] = useState(true);
  const [version, setVersion] = useState<string | null>(null);
  const latestSettings = useRef<Settings>(defaultSettings);
  const notify = useNotify();

  // The tray app watches the CPU temperature; while this window is in use its warning shows here.
  useEffect(() => onHostEvent("temp-alert", (message) => notify(message, "warn")), [notify]);

  useEffect(() => announceReady(), []);

  useEffect(() => {
    void loadSettings().then((loaded) => {
      latestSettings.current = loaded.settings;
      setSettings(loaded.settings);
      setAutostart(loaded.autostart);
      setVersion(loaded.version);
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
  useGameInfo(lag.status?.games, lag.status?.recording ?? false);
  const cooling = useCoolingCheck();
  const gameMode = useGameModeStatus();
  usePowerSourceStatus();
  const updates = useUpdates(version);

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
  const openGroup = (next: SettingsGroup) => {
    setGroup(next);
    setView("settings");
  };
  const openLag = () => {
    setDiagnostics((open) => (open.includes("lag") ? open : [...open, "lag"]));
    setView("performance");
    // The section sits at the end of the page: bring it into sight once the page has drawn.
    setTimeout(() => document.getElementById("lag-detective")?.scrollIntoView({ block: "start", behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth" }), 60);
  };

  const battery = batteryNow(status.data, browserBattery);
  const started = status.data !== null || status.error !== null;

  /** Home, Performance and Battery need the status report; until it comes they show its outline. */
  const needsStatus = (render: (report: StatusReport) => React.ReactNode) =>
    status.data ? (
      render(status.data)
    ) : status.error ? (
      <Card className="text-muted-foreground px-4 py-10 text-center">Cannot reach the background service: {status.error}</Card>
    ) : (
      <StatusSkeleton />
    );

  const pages: NavItem<View>[] = [
    { value: "home", label: "Home", icon: <House /> },
    { value: "performance", label: "Performance", icon: <Gauge /> },
    { value: "battery", label: "Battery", icon: <BatteryCharging /> },
    { value: "games", label: "Games", icon: <Gamepad2 />, count: lag.status?.games.length || undefined },
    { value: "apps", label: "Apps", icon: <LayoutGrid />, count: apps.data?.length },
  ];

  return (
    <>
      <Splash done={started} />

      <nav aria-label="Pages" className="flex w-[208px] shrink-0 flex-col gap-1 border-r px-2.5 py-3">
        {pages.map((item) => (
          <NavButton key={item.value} item={item} active={view === item.value} onClick={setView} />
        ))}
        <div className="flex-1" />
        <NavButton
          item={{ value: "settings", label: "Settings", icon: <SlidersHorizontal />, note: updates.available ? "Update" : undefined }}
          active={view === "settings"}
          onClick={setView}
        />
        <div className="mx-3 mt-2 border-t pt-3 pb-1 text-xs">
          <div className="text-muted-foreground">Background service</div>
          <div className="mt-0.5 flex items-center gap-1.5 font-medium" role="status">
            <span aria-hidden className={cn("size-1.5 rounded-full", status.error ? "bg-destructive" : status.data ? "bg-ok" : "bg-muted-foreground")} />
            {status.error ? "Not answering" : status.data ? "Running" : "Connecting…"}
          </div>
        </div>
      </nav>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="mx-auto flex h-[60px] w-full max-w-[1680px] shrink-0 items-center gap-3 px-6">
          <h1 className="shrink-0 text-[20px] font-semibold tracking-tight">{titles[view]}</h1>
          {!isHosted && <Badge variant="warn">Sample data</Badge>}
          <RunningBadges>
            <RecordingBadge lag={lag} onOpen={openLag} />
            <GameModeBadge status={gameMode} onOpen={() => setView("games")} />
          </RunningBadges>
          {status.data?.firmware.state ? (
            <ProfilePicker status={status.data} settings={settings} busy={busy} run={run} onEdit={() => openGroup("profiles")} />
          ) : (
            <div className="flex-1" />
          )}
          <Button aria-label="Refresh" title="Refresh" aria-busy={refreshing} onClick={() => void refreshByHand()} className="text-muted-foreground -mr-2 size-8 shrink-0 px-0">
            <RefreshCw className={cn("size-4", refreshing && "animate-spin")} />
          </Button>
        </header>

        <main key={view} aria-label={titles[view]} className={cn("min-h-0 flex-1", view === "apps" ? "overflow-hidden" : "overflow-y-auto", "[scrollbar-gutter:stable]")}>
          <div className={cn("enter mx-auto flex w-full max-w-[1680px] flex-col gap-3 px-6 pt-0.5 pb-6", view === "apps" && "h-full")}>
            {view === "home" &&
              needsStatus((report) => (
                <Home
                  status={report}
                  settings={settings}
                  battery={battery}
                  gameMode={gameMode}
                  busy={busy}
                  run={run}
                  onChanged={refresh}
                  onOpen={setView}
                  onDrives={() => openGroup("about")}
                />
              ))}
            {view === "performance" &&
              needsStatus((report) => (
                <Performance
                  status={report}
                  settings={settings}
                  onSettings={changeSettings}
                  busy={busy}
                  run={run}
                  onChanged={refresh}
                  lag={lag}
                  cooling={cooling}
                  diagnostics={diagnostics}
                  onDiagnostics={setDiagnostics}
                  onGames={() => setView("games")}
                />
              ))}
            {view === "battery" &&
              needsStatus((report) => (
                <BatteryView status={report} battery={battery} browser={browserBattery} settings={settings} onSettings={changeSettings} busy={busy} run={run} />
              ))}
            {view === "games" && <GamesView lag={lag} settings={settings} onSettings={changeSettings} />}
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
                group={group}
                onGroup={setGroup}
                updates={updates}
              />
            )}
          </div>
        </main>
      </div>
    </>
  );
}
