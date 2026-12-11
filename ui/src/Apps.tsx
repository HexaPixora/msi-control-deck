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
        className="focus-inset focus-visible:bg-accent/60 flex min-w-0 flex-1 items-center gap-2.5 py-2 pr-2 pl-3 text-left"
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
    <div className="flex min-h-0 flex-1 flex-col gap-2">
      <div className="flex shrink-0 items-center gap-2">
        <div className="w-44 shrink-0">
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
        <div className="relative flex-1">
          <Search className="text-muted-foreground pointer-events-none absolute top-2 left-2 size-3.5" />
          <Input className="pl-7" placeholder="Filter" value={query} onChange={(e) => onQuery(e.target.value)} aria-label="Filter list" />
        </div>
      </div>

      <Card className="min-h-0 flex-1 overflow-hidden">
        <ul key={tab} className="enter h-full overflow-y-auto">
          {tab === "apps" && visibleApps.map((app) => <AppRow key={app.key} app={app} share={app.privateBytes / largest} onChanged={onChanged} confirm={settings.confirmStop} />)}
          {tab === "services" && visibleServices.map((service) => <ServiceRow key={service.name} service={service} onChanged={onChanged} confirm={settings.confirmStop} />)}
          {((tab === "apps" && apps && visibleApps.length === 0) || (tab === "services" && services && visibleServices.length === 0)) && (
            <li className="text-muted-foreground px-3 py-6 text-center text-xs">Nothing matches "{query}".</li>
          )}
          {((tab === "apps" && !apps) || (tab === "services" && !services)) && <ListSkeleton />}
        </ul>
      </Card>
    </div>
  );
}
