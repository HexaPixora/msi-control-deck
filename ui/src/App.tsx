import { ChevronRight, LoaderCircle, Lock, RefreshCw, Search, Square } from "lucide-react";
import { Home } from "@/Home";
import { SettingsView } from "@/Settings";
import { ListSkeleton, Splash, StatusSkeleton } from "@/Loading";
import { applyTheme, defaultSettings, intervals, loadSettings, saveSettings, type Settings } from "@/lib/settings";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Badge, Button, Card, Input, Tabs } from "@/components/ui";
import { isHosted, request } from "@/lib/bridge";
import type { AppInfo, ServiceInfo, StatusReport, StopResult } from "@/lib/types";
import { cn, formatBytes } from "@/lib/utils";

type Tab = "apps" | "services";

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

const iconCache = new Map<string, Promise<string | null>>();

function AppIcon({ path, name }: { path: string | null; name: string }) {
  const [src, setSrc] = useState<string | null>(null);

  useEffect(() => {
    if (!path) return;
    let alive = true;
    if (!iconCache.has(path)) {
      iconCache.set(path, request<string | null>("icon", path).catch(() => null));
    }
    void iconCache.get(path)!.then((value) => alive && setSrc(value));
    return () => {
      alive = false;
    };
  }, [path]);

  return src ? (
    <img src={src} alt="" className="size-7 shrink-0 rounded-md" />
  ) : (
    <div className="bg-secondary text-muted-foreground flex size-7 shrink-0 items-center justify-center rounded-md text-xs font-semibold">
      {name.charAt(0).toUpperCase()}
    </div>
  );
}

/** Runs a stop command and keeps its outcome so the row can show it. */
function useStop(onChanged: () => void) {
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<StopResult | null>(null);

  const run = useCallback(
    async (command: string, arg: string) => {
      setBusy(true);
      setResult(null);
      try {
        setResult(await request<StopResult>(command, arg));
      } catch (e) {
        setResult({ stopped: false, message: e instanceof Error ? e.message : String(e) });
      } finally {
        setBusy(false);
        onChanged();
      }
    },
    [onChanged],
  );

  return { busy, result, run, dismiss: () => setResult(null) };
}

function StopButton({ label, busy, onClick, confirm }: { label: string; busy: boolean; onClick: () => void; confirm?: boolean }) {
  const [asking, setAsking] = useState(false);

  if (asking) {
    return (
      <span className="mr-2 flex shrink-0 gap-1">
        <Button
          variant="outline"
          className="text-destructive h-6 px-2 text-[11px]"
          onClick={() => {
            setAsking(false);
            onClick();
          }}
        >
          Stop
        </Button>
        <Button variant="outline" className="h-6 px-2 text-[11px]" onClick={() => setAsking(false)}>
          Cancel
        </Button>
      </span>
    );
  }

  return (
    <Button aria-label={label} title={label} disabled={busy} onClick={confirm ? () => setAsking(true) : onClick} className="hover:text-destructive mr-2 size-7 shrink-0 px-0">
      {busy ? <LoaderCircle className="size-3.5 animate-spin" /> : <Square className="size-3 fill-current" />}
    </Button>
  );
}

function StopNote({ result, onForce, onDismiss }: { result: StopResult; onForce?: () => void; onDismiss: () => void }) {
  return (
    <div role="status" className={cn("space-y-1.5 px-3 py-2 text-[11px]", result.stopped ? "bg-ok/10 text-ok" : "bg-warn/10 text-warn")}>
      <div>{result.message}</div>
      {result.failures?.filter((f) => f !== result.message).map((failure) => <div key={failure}>{failure}</div>)}
      <div className="flex gap-1.5">
        {result.needsForce && onForce && (
          <Button variant="outline" className="text-destructive h-6 px-2 text-[11px]" onClick={onForce}>
            Force stop
          </Button>
        )}
        <Button variant="outline" className="text-foreground h-6 px-2 text-[11px]" onClick={onDismiss}>
          {result.needsForce ? "Leave it running" : "Dismiss"}
        </Button>
      </div>
    </div>
  );
}

function AppRow({ app, share, onChanged, confirm }: { app: AppInfo; share: number; onChanged: () => void; confirm: boolean }) {
  const [open, setOpen] = useState(false);
  const stop = useStop(onChanged);

  return (
    <li className="border-b last:border-b-0">
      <div className="hover:bg-accent/60 flex items-center">
      <button
        onClick={() => setOpen(!open)}
        aria-expanded={open}
        className="focus-visible:bg-accent/60 flex min-w-0 flex-1 items-center gap-2.5 py-2 pr-2 pl-3 text-left outline-none"
      >
        <AppIcon path={app.exePath} name={app.name} />
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-1.5">
            <span className="truncate font-medium">{app.name}</span>
            {app.isProtected && <Lock className="text-muted-foreground size-3 shrink-0" aria-label="Protected" />}
          </div>
          <div className="text-muted-foreground truncate text-[11px]">
            {[app.publisher, `${app.processCount} ${app.processCount === 1 ? "process" : "processes"}`, app.services.length > 0 && `${app.services.length} ${app.services.length === 1 ? "service" : "services"}`]
              .filter(Boolean)
              .join(" Â· ")}
          </div>
        </div>
        <div className="w-20 shrink-0 text-right">
          <div className="font-medium tabular-nums">{formatBytes(app.privateBytes)}</div>
          <div className="bg-secondary mt-1 h-1 overflow-hidden rounded-full">
            <div className="bg-primary/70 h-full rounded-full" style={{ width: `${Math.max(2, share * 100)}%` }} />
          </div>
        </div>
        <ChevronRight className={cn("text-muted-foreground size-3.5 shrink-0 transition-transform", open && "rotate-90")} />
      </button>
        {app.isProtected ? (
          <span className="mr-2 size-7 shrink-0" />
        ) : (
          <StopButton label={`Stop ${app.name}`} busy={stop.busy} confirm={confirm} onClick={() => void stop.run("stop-app", app.key)} />
        )}
      </div>
      {stop.result && (
        <StopNote result={stop.result} onForce={() => void stop.run("force-stop-app", app.key)} onDismiss={stop.dismiss} />
      )}
      {open && (
        <div className="bg-muted/40 text-muted-foreground space-y-1 px-3 py-2 pl-[50px] text-[11px]">
          {app.isProtected && <div>Protected: Windows or security component, cannot be stopped from here.</div>}
          <div className="break-all select-text">{app.exePath ?? "Path not readable"}</div>
          <div className="tabular-nums">Working set {formatBytes(app.workingSetBytes)}</div>
          {app.services.length > 0 && (
            <div className="flex flex-wrap gap-1 pt-0.5">
              {app.services.map((service) => (
                <Badge key={service} variant="outline">
                  {service}
                </Badge>
              ))}
            </div>
          )}
        </div>
      )}
    </li>
  );
}

function ServiceRow({ service, onChanged, confirm }: { service: ServiceInfo; onChanged: () => void; confirm: boolean }) {
  const stop = useStop(onChanged);

  return (
    <li className="border-b last:border-b-0">
      <div className="flex items-center gap-2.5 py-2 pl-3">
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-1.5">
            <span className="truncate font-medium">{service.displayName}</span>
            {service.isProtected && <Lock className="text-muted-foreground size-3 shrink-0" aria-label="Protected" />}
          </div>
          <div className="text-muted-foreground truncate text-[11px]">{service.name}</div>
        </div>
        <Badge variant="outline">{service.startMode}</Badge>
        {service.isProtected ? (
          <span className="mr-2 size-7 shrink-0" />
        ) : (
          <StopButton label={`Stop ${service.displayName}`} busy={stop.busy} confirm={confirm} onClick={() => void stop.run("stop-service", service.name)} />
        )}
      </div>
      {stop.result && <StopNote result={stop.result} onDismiss={stop.dismiss} />}
    </li>
  );
}

export default function App() {
  const [tab, setTab] = useState<Tab>("apps");
  const [query, setQuery] = useState("");

  const [view, setView] = useState<"home" | "apps" | "settings">("home");
  const [settings, setSettings] = useState<Settings>(defaultSettings);
  const [autostart, setAutostart] = useState(true);
  const latestSettings = useRef<Settings>(defaultSettings);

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
  const services = usePolled<ServiceInfo[]>("services", every.services, view === "apps" && tab === "services");

  const needle = query.trim().toLowerCase();
  const visibleApps = useMemo(
    () =>
      (apps.data ?? []).filter(
        (a) => (settings.showProtected || !a.isProtected) && (!needle || a.name.toLowerCase().includes(needle) || a.publisher?.toLowerCase().includes(needle)),
      ),
    [apps.data, needle, settings.showProtected],
  );
  const visibleServices = useMemo(
    () => (services.data ?? []).filter((s) => !needle || s.displayName.toLowerCase().includes(needle) || s.name.toLowerCase().includes(needle)),
    [services.data, needle],
  );
  const largest = apps.data?.[0]?.privateBytes ?? 1;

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

  const started = status.data !== null || status.error !== null;

  return (
    <div className="relative flex h-full flex-col">
      <Splash done={started} />
      <header className="flex items-center gap-2 px-3 pt-3 pb-2">
        <h1 className="text-sm font-semibold">Control Deck</h1>
        {!isHosted && <Badge variant="warn">Sample data</Badge>}
        {status.error && <Badge variant="destructive">Agent offline</Badge>}
        <div className="flex-1" />
        <Button aria-label="Refresh" aria-busy={refreshing} onClick={() => void refreshByHand()}>
          <RefreshCw className={cn("size-3.5", refreshing && "animate-spin")} />
        </Button>
      </header>

      <nav className="px-3 pb-2" aria-label="Sections">
        <Tabs
          value={view}
          onChange={setView}
          items={[
            { value: "home", label: "Home" },
            { value: "apps", label: "Apps", count: apps.data?.length },
            { value: "settings", label: "Settings" },
          ]}
        />
      </nav>

      {view === "home" && (
        <div className="enter min-h-0 flex-1 overflow-y-auto px-3 pb-3">
          {status.data ? (
            <Home status={status.data} settings={settings} onChanged={refresh} onEditProfiles={() => setView("settings")} />
          ) : status.error ? (
            <Card className="text-muted-foreground px-3 py-6 text-center text-xs">Cannot reach the agent: {status.error}</Card>
          ) : (
            <StatusSkeleton sensors={settings.showSensors} memory={settings.showMemory} />
          )}
        </div>
      )}

      {view === "settings" && (
        <SettingsView settings={settings} onChange={changeSettings} autostart={autostart} onAutostart={changeAutostart} status={status.data} />
      )}

      {view === "apps" && (
        <div className="enter flex min-h-0 flex-1 flex-col">
          <div className="flex items-center gap-2 px-3">
            <div className="w-44 shrink-0">
              <Tabs
                value={tab}
                onChange={setTab}
                items={[
                  { value: "apps", label: "Apps", count: apps.data?.length },
                  { value: "services", label: "Services", count: services.data?.length },
                ]}
              />
            </div>
            <div className="relative flex-1">
              <Search className="text-muted-foreground pointer-events-none absolute top-2 left-2 size-3.5" />
              <Input className="pl-7" placeholder="Filter" value={query} onChange={(e) => setQuery(e.target.value)} aria-label="Filter list" />
            </div>
          </div>

          <Card className="m-3 mt-2 min-h-0 flex-1 overflow-hidden">
            <ul key={tab} className="enter h-full overflow-y-auto">
              {tab === "apps" && visibleApps.map((app) => <AppRow key={app.key} app={app} share={app.privateBytes / largest} onChanged={refresh} confirm={settings.confirmStop} />)}
              {tab === "services" && visibleServices.map((service) => <ServiceRow key={service.name} service={service} onChanged={refresh} confirm={settings.confirmStop} />)}
              {((tab === "apps" && apps.data && visibleApps.length === 0) || (tab === "services" && services.data && visibleServices.length === 0)) && (
                <li className="text-muted-foreground px-3 py-6 text-center text-xs">Nothing matches "{query}".</li>
              )}
              {((tab === "apps" && !apps.data) || (tab === "services" && !services.data)) && <ListSkeleton />}
            </ul>
          </Card>
        </div>
      )}
    </div>
  );
}
