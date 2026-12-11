import { Activity, Circle, LoaderCircle, Play, Square, Thermometer, X } from "lucide-react";
import { useCallback, useEffect, useState } from "react";
import { Badge, Button, Input, Progress, Section } from "@/components/ui";
import { request } from "@/lib/bridge";
import { duration, normalizeGame, percent, type CoolingCheckResult, type LagReport, type LagStatus } from "@/lib/lag";
import { cn } from "@/lib/utils";

// The lag detective: records why games slow down (heat, power caps, memory,
// background apps) and shows a short report. Reads only; the agent does the
// recording, so it keeps going while the panel is closed.

const severityVariant = { high: "destructive", medium: "warn", low: "secondary" } as const;
const causeLabel: Record<string, string> = { cpu: "CPU heat or limit", gpu: "GPU cap", memory: "memory", none: "" };

function message(e: unknown) {
  return e instanceof Error ? e.message : String(e);
}

function ShareRow({ label, share, detail }: { label: string; share: number; detail?: string | null }) {
  const tone = share >= 0.3 ? "destructive" : share >= 0.1 ? "warn" : "default";
  return (
    <div className="px-3 py-1.5">
      <div className="mb-1 flex items-baseline justify-between gap-2 text-[12px]">
        <span className="font-medium">{label}</span>
        <span className="text-muted-foreground tabular-nums">
          {detail && <span className="mr-2">{detail}</span>}
          {percent(share)}
        </span>
      </div>
      <Progress value={share * 100} tone={tone} />
    </div>
  );
}

function Report({ report, live }: { report: LagReport; live: boolean }) {
  const when = new Date(report.startedAt);
  const cpuDetail = report.cpu.maxTemperatureC != null ? `max ${Math.round(report.cpu.maxTemperatureC)} °C` : null;
  const gpuDetail = [
    report.gpu.maxTemperatureC != null ? `max ${Math.round(report.gpu.maxTemperatureC)} °C` : null,
    report.gpu.averagePowerW != null ? `${Math.round(report.gpu.averagePowerW)} W` : null,
  ]
    .filter(Boolean)
    .join(", ");
  const memoryDetail = report.memory.totalBytes > 0 ? `peak ${percent(report.memory.peakUsedShare)} used` : null;

  return (
    <div className="border-t">
      <div className="flex items-center gap-2 border-b px-3 py-2">
        <div className="min-w-0 flex-1">
          <div className="truncate font-medium">{live ? "So far" : report.game ? report.game : "Last session"}</div>
          <div className="text-muted-foreground text-[11px]">
            {duration(report.totalSeconds)}
            {!live && ` · ${when.toLocaleDateString(undefined, { month: "short", day: "numeric" })} ${when.toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" })}`}
            {report.trimmed && " · last 2 hours only"}
          </div>
        </div>
        {report.findings.length === 0 ? <Badge variant="ok">No slowdown found</Badge> : <Badge variant={severityVariant[report.findings[0].severity]}>{report.findings.length} causes</Badge>}
      </div>

      <div className="py-1">
        {report.cpu.available && <ShareRow label="CPU hot or held back" share={report.cpu.throttledShare} detail={cpuDetail} />}
        {report.gpu.available && <ShareRow label="GPU capped while busy" share={report.gpu.cappedShare} detail={gpuDetail || null} />}
        <ShareRow label="Memory pressure" share={report.memory.pressureShare} detail={memoryDetail} />
      </div>

      {report.findings.length > 0 && (
        <ul className="border-t">
          {report.findings.map((finding, i) => (
            <li key={`${finding.cause}-${i}`} className="border-b px-3 py-2 last:border-b-0">
              <div className="flex items-start gap-2">
                <Circle className={cn("mt-1 size-2 shrink-0 fill-current", finding.severity === "high" ? "text-destructive" : finding.severity === "medium" ? "text-warn" : "text-muted-foreground")} />
                <div className="min-w-0">
                  <div className="text-[12px]">{finding.message}</div>
                  <div className="text-muted-foreground mt-0.5 text-[11px]">{finding.tip}</div>
                </div>
              </div>
            </li>
          ))}
        </ul>
      )}

      {(report.worstMinutes.length > 0 || report.topBackground.length > 0) && (
        <div className="text-muted-foreground space-y-1 border-t px-3 py-2 text-[11px]">
          {report.worstMinutes.length > 0 && (
            <div>
              <span className="text-foreground font-medium">Worst minutes: </span>
              {report.worstMinutes
                .map((m) => `${m.minute + 1}${causeLabel[m.mainCause] ? ` (${causeLabel[m.mainCause]}, ${percent(m.problemShare)})` : ""}`)
                .join(" · ")}
            </div>
          )}
          {report.topBackground.length > 0 && (
            <div>
              <span className="text-foreground font-medium">Busy in the background: </span>
              {report.topBackground.map((p) => `${p.name} ${p.averageCpuPercent}%`).join(", ")}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

function Games({ games, onSave }: { games: string[]; onSave: (games: string[]) => Promise<void> }) {
  const [draft, setDraft] = useState("");
  const add = () => {
    const name = normalizeGame(draft);
    if (!name) return;
    setDraft("");
    if (!games.includes(name)) void onSave([...games, name]);
  };

  return (
    <div className="border-t px-3 py-2">
      <div className="font-medium">Record on its own while playing</div>
      <div className="text-muted-foreground mt-0.5 text-[11px]">Recording starts when one of these programs runs and stops shortly after it closes.</div>
      {games.length > 0 && (
        <div className="mt-2 flex flex-wrap gap-1">
          {games.map((game) => (
            <Badge key={game} variant="outline" className="pr-1">
              {game}.exe
              <button aria-label={`Remove ${game}`} className="hover:bg-accent rounded p-0.5" onClick={() => void onSave(games.filter((g) => g !== game))}>
                <X className="size-3" />
              </button>
            </Badge>
          ))}
        </div>
      )}
      <form
        className="mt-2 flex gap-1.5"
        onSubmit={(e) => {
          e.preventDefault();
          add();
        }}
      >
        <Input aria-label="Game program name" placeholder="game.exe" value={draft} onChange={(e) => setDraft(e.target.value)} />
        <Button type="submit" variant="outline" disabled={!draft.trim()}>
          Add
        </Button>
      </form>
    </div>
  );
}

/** The idle cooling health check, as its own section. */
export function CoolingHealth() {
  const [result, setResult] = useState<CoolingCheckResult | null>(null);
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const check = async () => {
    setChecking(true);
    setError(null);
    try {
      setResult(await request<CoolingCheckResult>("cooling-check", undefined, 30000));
    } catch (e) {
      setError(message(e));
    } finally {
      setChecking(false);
    }
  };

  const variant = result?.verdict === "Healthy" ? "ok" : result?.verdict === "NeedsService" ? "destructive" : "secondary";
  const label = { Healthy: "Healthy", NeedsService: "Needs service", Busy: "Too busy", Unknown: "Unknown" };

  return (
    <Section
      icon={<Thermometer />}
      title="Cooling health"
      aside={
        <Button variant="outline" className="h-6 px-2 text-[11px]" disabled={checking} onClick={() => void check()}>
          {checking && <LoaderCircle className="size-3 animate-spin" />}
          {checking ? "Checking" : "Check"}
        </Button>
      }
    >
      <div className="text-muted-foreground text-[11px]">Shows whether the fans and thermal paste need service. Close games and heavy apps first; it takes a few seconds.</div>
      {result && (
        <div className="mt-2 space-y-1" role="status">
          <div className="flex flex-wrap items-center gap-1.5">
            <Badge variant={variant}>{label[result.verdict]}</Badge>
            <span className="text-muted-foreground text-[11px] tabular-nums">
              {[
                result.cpuTemperatureC != null ? `CPU ${Math.round(result.cpuTemperatureC)} °C` : null,
                result.gpuTemperatureC != null ? `GPU ${Math.round(result.gpuTemperatureC)} °C` : null,
                result.cpuBusyPercent != null ? `CPU ${Math.round(result.cpuBusyPercent)}% busy` : null,
              ]
                .filter(Boolean)
                .join(" · ")}
            </span>
          </div>
          <div className="text-[12px]">{result.message}</div>
          {result.tip && <div className="text-muted-foreground text-[11px]">{result.tip}</div>}
        </div>
      )}
      {error && <div className="text-warn mt-1.5 text-[11px]">{error}</div>}
    </Section>
  );
}

/** The lag detective section. Self-contained: it polls the agent on its own. */
export function LagSection() {
  const [status, setStatus] = useState<LagStatus | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [now, setNow] = useState(() => Date.now());

  const refresh = useCallback(async () => {
    try {
      setStatus(await request<LagStatus>("lag-status"));
      setError(null);
    } catch (e) {
      setError(message(e));
    }
  }, []);

  // Every 3 s while recording, otherwise every 15 s to notice an automatic start.
  const recording = status?.recording ?? false;
  useEffect(() => {
    void refresh();
    const timer = setInterval(() => void refresh(), recording ? 3000 : 15000);
    return () => clearInterval(timer);
  }, [refresh, recording]);

  useEffect(() => {
    if (!recording) return;
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(timer);
  }, [recording]);

  const run = async (command: "lag-start" | "lag-stop" | "lag-games-set", arg?: string) => {
    setBusy(true);
    try {
      setStatus(await request<LagStatus>(command, arg));
      setError(null);
    } catch (e) {
      setError(message(e));
    } finally {
      setBusy(false);
    }
  };

  const elapsed = status?.startedAt ? (now - new Date(status.startedAt).getTime()) / 1000 : 0;
  const report = status?.recording ? status.current : status?.lastReport;

  return (
    <Section
      flush
      icon={<Activity />}
      title="Lag detective"
      aside={
        status && (
          <Button variant="outline" className="h-6 px-2 text-[11px]" disabled={busy} onClick={() => void run(status.recording ? "lag-stop" : "lag-start")}>
            {busy ? <LoaderCircle className="size-3 animate-spin" /> : status.recording ? <Square className="size-3" /> : <Play className="size-3" />}
            {status.recording ? "Stop" : "Record"}
          </Button>
        )
      }
    >
      {(status?.recording || status?.gpuError || error || (status && !report)) && (
        <div className="space-y-1 px-3 pb-2 text-[11px]">
          {status?.recording && (
            <div role="status" className="flex items-center gap-2">
              <span className="bg-destructive size-2 animate-pulse rounded-full" />
              <span className="tabular-nums">Recording {duration(elapsed)}</span>
              <span className="text-muted-foreground truncate">{status.mode === "auto" && status.game ? `while ${status.game} runs` : "until you stop it"}</span>
            </div>
          )}
          {status?.gpuError && <div className="text-warn">Graphics card readings are missing: {status.gpuError}.</div>}
          {error && <div className="text-warn">{error}</div>}
          {status && !report && (
            <div className="text-muted-foreground">
              {status.recording ? "The first readings arrive in a few seconds." : "Press Record before you play, or add your game below. Afterwards this shows what slowed it down and how to fix it."}
            </div>
          )}
        </div>
      )}

      {report && <Report report={report} live={status?.recording ?? false} />}
      {status && <Games games={status.games} onSave={(games) => run("lag-games-set", JSON.stringify(games))} />}
    </Section>
  );
}
