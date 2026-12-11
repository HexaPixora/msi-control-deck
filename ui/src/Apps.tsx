import { ChevronRight, LoaderCircle, Lock, Search, Square } from "lucide-react";
import { useMemo, useCallback, useEffect, useState } from "react";
import { ListSkeleton } from "@/Loading";
import { Badge, Button, Card, Input, Tabs } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { Settings } from "@/lib/settings";
import type { AppInfo, ServiceInfo, StopResult } from "@/lib/types";
import { cn, formatBytes } from "@/lib/utils";

export type ListTab = "apps" | "services";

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
      <span className="flex shrink-0 gap-1">
        <Button
          variant="outline"
          className="text-destructive h-6 px-2 text-xs"
          onClick={() => {
            setAsking(false);
            onClick();
          }}
        >
          Stop
        </Button>
        <Button variant="outline" className="h-6 px-2 text-xs" onClick={() => setAsking(false)}>
          Cancel
        </Button>
      </span>
    );
  }

  return (
    <Button aria-label={label} title={label} disabled={busy} onClick={confirm ? () => setAsking(true) : onClick} className="hover:text-destructive size-7 shrink-0 px-0">
      {busy ? <LoaderCircle className="size-3.5 animate-spin" /> : <Square className="size-3 fill-current" />}
    </Button>
  );
}

function StopNote({ result, onForce, onDismiss }: { result: StopResult; onForce?: () => void; onDismiss: () => void }) {
  return (
    <div role="status" className={cn("space-y-1.5 px-4 py-2 text-xs", result.stopped ? "bg-ok/10 text-ok" : "bg-warn/10 text-warn")}>
      <div>{result.message}</div>
      {result.failures?.filter((f) => f !== result.message).map((failure) => <div key={failure}>{failure}</div>)}
      <div className="flex gap-1.5">
        {result.needsForce && onForce && (
          <Button variant="outline" className="text-destructive h-6 px-2 text-xs" onClick={onForce}>
            Force stop
          </Button>
        )}
        <Button variant="outline" className="text-foreground h-6 px-2 text-xs" onClick={onDismiss}>
          {result.needsForce ? "Leave it running" : "Dismiss"}
        </Button>
      </div>
    </div>
  );
}

// One set of columns for the heading and every row, so they line up.
const appColumns = "grid grid-cols-[minmax(0,1fr)_minmax(0,180px)_90px_190px_16px] items-center gap-4";
const serviceColumns = "grid grid-cols-[minmax(0,1fr)_minmax(0,240px)_90px] items-center gap-4";
/** The stop button's own column, at the end of every row. */
const stopColumn = "flex min-w-10 shrink-0 justify-end pr-3";

function AppRow({ app, share, onChanged, confirm }: { app: AppInfo; share: number; onChanged: () => void; confirm: boolean }) {
  const [open, setOpen] = useState(false);
  const stop = useStop(onChanged);

  return (
    <li className="border-b last:border-b-0">
      <div className="hover:bg-accent/50 flex items-center">
        <button onClick={() => setOpen(!open)} aria-expanded={open} className={cn("focus-inset min-w-0 flex-1 py-2 pr-2 pl-4 text-left", appColumns)}>
          <span className="flex min-w-0 items-center gap-3">
            <AppIcon path={app.exePath} name={app.name} />
            <span className="truncate font-medium">{app.name}</span>
            {app.isProtected && <Lock className="text-muted-foreground size-3 shrink-0" aria-label="Protected" />}
          </span>
          <span className="text-muted-foreground truncate">{app.publisher ?? "Unknown publisher"}</span>
          <span className="text-muted-foreground text-right tabular-nums">{app.processCount}</span>
          <span className="flex items-center gap-3">
            <span className="bg-secondary h-1.5 flex-1 overflow-hidden rounded-full">
              <span className="bg-brand/80 block h-full rounded-full" style={{ width: `${Math.max(2, share * 100)}%` }} />
            </span>
            <span className="w-[68px] text-right font-medium tabular-nums">{formatBytes(app.privateBytes)}</span>
          </span>
          <ChevronRight className={cn("text-muted-foreground size-3.5 transition-transform", open && "rotate-90")} aria-hidden />
        </button>
        <span className={stopColumn}>
          {!app.isProtected && <StopButton label={`Stop ${app.name}`} busy={stop.busy} confirm={confirm} onClick={() => void stop.run("stop-app", app.key)} />}
        </span>
      </div>
      {stop.result && <StopNote result={stop.result} onForce={() => void stop.run("force-stop-app", app.key)} onDismiss={stop.dismiss} />}
      {open && (
        <div className="bg-muted/40 text-muted-foreground space-y-1 px-4 py-2.5 pl-[56px] text-xs">
          {app.isProtected && <div>Protected: Windows or security component, cannot be stopped from here.</div>}
          <div className="break-all select-text">{app.exePath ?? "Path not readable"}</div>
          <div className="tabular-nums">Working set {formatBytes(app.workingSetBytes)}</div>
          {app.services.length > 0 && (
            <div className="flex flex-wrap items-center gap-1 pt-0.5">
              <span className="mr-1">Services</span>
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
      <div className="hover:bg-accent/50 flex min-h-[42px] items-center">
        <div className={cn("min-w-0 flex-1 pl-4", serviceColumns)}>
          <span className="flex min-w-0 items-center gap-2">
            <span className="truncate font-medium">{service.displayName}</span>
            {service.isProtected && <Lock className="text-muted-foreground size-3 shrink-0" aria-label="Protected" />}
          </span>
          <span className="text-muted-foreground truncate">{service.name}</span>
          <span className="text-muted-foreground">{service.startMode}</span>
        </div>
        <span className={stopColumn}>
          {!service.isProtected && <StopButton label={`Stop ${service.displayName}`} busy={stop.busy} confirm={confirm} onClick={() => void stop.run("stop-service", service.name)} />}
        </span>
      </div>
      {stop.result && <StopNote result={stop.result} onDismiss={stop.dismiss} />}
    </li>
  );
}

/** Running apps and services, largest first, each with a stop button. */
export function AppsView({
  apps,
  services,
  tab,
  onTab,
  query,
  onQuery,
  settings,
  onChanged,
}: {
  apps: AppInfo[] | null;
  services: ServiceInfo[] | null;
  tab: ListTab;
  onTab: (tab: ListTab) => void;
  query: string;
  onQuery: (query: string) => void;
  settings: Settings;
  onChanged: () => void;
}) {
  const needle = query.trim().toLowerCase();
  const visibleApps = useMemo(
    () =>
      (apps ?? []).filter(
        (a) => (settings.showProtected || !a.isProtected) && (!needle || a.name.toLowerCase().includes(needle) || a.publisher?.toLowerCase().includes(needle)),
      ),
    [apps, needle, settings.showProtected],
  );
  const visibleServices = useMemo(
    () => (services ?? []).filter((s) => !needle || s.displayName.toLowerCase().includes(needle) || s.name.toLowerCase().includes(needle)),
    [services, needle],
  );
  const largest = apps?.[0]?.privateBytes ?? 1;

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div className="flex shrink-0 items-center gap-3">
        <div className="w-60 shrink-0">
          <Tabs
            label="List"
            value={tab}
            onChange={onTab}
            items={[
              { value: "apps", label: "Apps", count: apps?.length },
              { value: "services", label: "Services", count: services?.length },
            ]}
          />
        </div>
        <div className="relative ml-auto w-72">
          <Search className="text-muted-foreground pointer-events-none absolute top-2 left-2.5 size-4" />
          <Input className="pl-8" placeholder={tab === "apps" ? "Search apps" : "Search services"} value={query} onChange={(e) => onQuery(e.target.value)} aria-label="Filter list" />
        </div>
      </div>

      <Card className="flex min-h-0 flex-1 flex-col overflow-hidden">
        {/* The same scrollbar room as the list below, so the headings stay over their columns. */}
        <div className="text-muted-foreground flex shrink-0 items-center overflow-hidden border-b text-xs [scrollbar-gutter:stable]" aria-hidden>
          {tab === "apps" ? (
            <div className={cn("min-w-0 flex-1 py-2 pr-2 pl-4", appColumns)}>
              <span>Name</span>
              <span>Publisher</span>
              <span className="text-right">Processes</span>
              <span className="text-right">Memory</span>
              <span />
            </div>
          ) : (
            <div className={cn("min-w-0 flex-1 py-2 pl-4", serviceColumns)}>
              <span>Name</span>
              <span>Service name</span>
              <span>Starts</span>
            </div>
          )}
          <span className={stopColumn} />
        </div>
        <ul key={tab} className="enter min-h-0 flex-1 overflow-y-auto [scrollbar-gutter:stable]">
          {tab === "apps" && visibleApps.map((app) => <AppRow key={app.key} app={app} share={app.privateBytes / largest} onChanged={onChanged} confirm={settings.confirmStop} />)}
          {tab === "services" && visibleServices.map((service) => <ServiceRow key={service.name} service={service} onChanged={onChanged} confirm={settings.confirmStop} />)}
          {((tab === "apps" && apps && visibleApps.length === 0) || (tab === "services" && services && visibleServices.length === 0)) && (
            <li className="text-muted-foreground px-4 py-10 text-center">{needle ? `Nothing matches "${query}".` : "Nothing to show."}</li>
          )}
          {((tab === "apps" && !apps) || (tab === "services" && !services)) && <ListSkeleton rows={10} />}
        </ul>
      </Card>
    </div>
  );
}
