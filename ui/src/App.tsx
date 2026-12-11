import { ChevronRight, Cpu, Fan, Lock, MonitorCog, RefreshCw, Search, ShieldAlert } from "lucide-react";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Badge, Button, Card, Input, Progress, Tabs } from "@/components/ui";
import { isHosted, request } from "@/lib/bridge";
import type { AppInfo, ServiceInfo, StatusReport } from "@/lib/types";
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

function Sensors({ status }: { status: StatusReport }) {
  const state = status.firmware.state;

  if (!state) {
    return (
      <Card className="border-warn/30 flex items-start gap-2.5 px-3 py-2.5">
        <ShieldAlert className="text-warn mt-0.5 size-4 shrink-0" />
        <div>
          <div className="font-medium">Temperatures and fan are unavailable</div>
          <div className="text-muted-foreground mt-0.5 text-xs">
            {status.elevated
              ? status.firmware.error
              : "The agent is running without Administrator rights, so it cannot read the firmware."}
          </div>
        </div>
      </Card>
    );
  }

  return (
    <>
      <div className="flex gap-2">
        <Stat icon={<Cpu className="size-3.5" />} label="CPU" value={String(state.cpuTemperatureC)} unit="°C" tone={tempTone(state.cpuTemperatureC)} />
        <Stat icon={<MonitorCog className="size-3.5" />} label="GPU" value={String(state.gpuTemperatureC)} unit="°C" tone={tempTone(state.gpuTemperatureC)} />
        <Stat icon={<Fan className="size-3.5" />} label="Fan" value={state.fanRpm.toLocaleString()} unit="RPM" />
      </div>
      <div className="flex flex-wrap gap-1.5">
        <Badge>Performance: {state.performanceMode === "LowPower" ? "Low power" : state.performanceMode}</Badge>
        <Badge>Fan: {state.fanMode}</Badge>
        <Badge variant={state.coolerBoost ? "ok" : "secondary"}>Cooler Boost {state.coolerBoost ? "on" : "off"}</Badge>
        {!state.isVerifiedController && <Badge variant="destructive">Unverified firmware {state.controllerVersion}</Badge>}
      </div>
    </>
  );
}

function Memory({ status }: { status: StatusReport }) {
  const { usedBytes, totalBytes, commitUsedBytes, commitLimitBytes, systemCacheBytes } = status.memory;
  const percent = (usedBytes / totalBytes) * 100;

  return (
    <Card className="px-3 py-2.5">
      <div className="flex items-baseline justify-between">
        <span className="text-muted-foreground text-[11px]">Memory</span>
        <span className="tabular-nums">
          <span className="font-semibold">{formatBytes(usedBytes)}</span>
          <span className="text-muted-foreground"> of {formatBytes(totalBytes)}</span>
        </span>
      </div>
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
  );
}

function AppRow({ app, share }: { app: AppInfo; share: number }) {
  const [open, setOpen] = useState(false);

  return (
    <li className="border-b last:border-b-0">
      <button
        onClick={() => setOpen(!open)}
        aria-expanded={open}
        className="hover:bg-accent/60 focus-visible:bg-accent/60 flex w-full items-center gap-2.5 px-3 py-2 text-left outline-none"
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
              .join(" · ")}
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

function ServiceRow({ service }: { service: ServiceInfo }) {
  return (
    <li className="flex items-center gap-2.5 border-b px-3 py-2 last:border-b-0">
      <div className="min-w-0 flex-1">
        <div className="truncate font-medium">{service.displayName}</div>
        <div className="text-muted-foreground truncate text-[11px]">{service.name}</div>
      </div>
      <Badge variant="outline">{service.startMode}</Badge>
    </li>
  );
}

export default function App() {
  const [tab, setTab] = useState<Tab>("apps");
  const [query, setQuery] = useState("");

  const status = usePolled<StatusReport>("status", 3000);
  const apps = usePolled<AppInfo[]>("apps", 5000);
  const services = usePolled<ServiceInfo[]>("services", 15000, tab === "services");

  const needle = query.trim().toLowerCase();
  const visibleApps = useMemo(
    () => (apps.data ?? []).filter((a) => !needle || a.name.toLowerCase().includes(needle) || a.publisher?.toLowerCase().includes(needle)),
    [apps.data, needle],
  );
  const visibleServices = useMemo(
    () => (services.data ?? []).filter((s) => !needle || s.displayName.toLowerCase().includes(needle) || s.name.toLowerCase().includes(needle)),
    [services.data, needle],
  );
  const largest = apps.data?.[0]?.privateBytes ?? 1;

  return (
    <div className="flex h-full flex-col">
      <header className="flex items-center gap-2 px-3 pt-3 pb-2">
        <h1 className="text-sm font-semibold">Control Deck</h1>
        {!isHosted && <Badge variant="warn">Sample data</Badge>}
        {status.error && <Badge variant="destructive">Agent offline</Badge>}
        <div className="flex-1" />
        <Button
          aria-label="Refresh"
          onClick={() => {
            void status.reload();
            void apps.reload();
            void services.reload();
          }}
        >
          <RefreshCw className="size-3.5" />
        </Button>
      </header>

      <div className="space-y-2 px-3">
        {status.data ? (
          <>
            <Sensors status={status.data} />
            <Memory status={status.data} />
          </>
        ) : (
          <Card className="text-muted-foreground px-3 py-6 text-center text-xs">
            {status.error ? `Cannot reach the agent: ${status.error}` : "Connecting to the agent…"}
          </Card>
        )}
      </div>

      <div className="mt-3 flex items-center gap-2 px-3">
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
        <ul className="h-full overflow-y-auto">
          {tab === "apps" && visibleApps.map((app) => <AppRow key={app.key} app={app} share={app.privateBytes / largest} />)}
          {tab === "services" && visibleServices.map((service) => <ServiceRow key={service.name} service={service} />)}
          {((tab === "apps" && apps.data && visibleApps.length === 0) || (tab === "services" && services.data && visibleServices.length === 0)) && (
            <li className="text-muted-foreground px-3 py-6 text-center text-xs">Nothing matches "{query}".</li>
          )}
          {((tab === "apps" && !apps.data) || (tab === "services" && !services.data)) && (
            <li className="text-muted-foreground px-3 py-6 text-center text-xs">Loading…</li>
          )}
        </ul>
      </Card>
    </div>
  );
}
