import { Activity, ChevronRight, Circle, LoaderCircle, Square, Thermometer } from "lucide-react";
import { useCallback, useEffect, useRef, useState } from "react";
import { Badge, Button, Collapsible, Progress } from "@/components/ui";
import { request } from "@/lib/bridge";
import { gameTitle } from "@/lib/games";
import { clock, duration, percent, reportOutcome, type CoolingCheckResult, type LagReport, type LagStatus } from "@/lib/lag";
import { useNotify } from "@/lib/notify";
import { cn } from "@/lib/utils";

// The lag detective: records why games slow down (heat, power caps, memory,
// background apps) and shows a short report, plus the idle cooling check. Reads
// only; the agent does the recording, so it keeps going while the window is closed.

const severityVariant = { high: "destructive", medium: "warn", low: "secondary" } as const;
const causeLabel: Record<string, string> = { cpu: "CPU heat or limit", gpu: "GPU cap", memory: "memory", disk: "drive reading", none: "" };

function message(e: unknown) {
  return e instanceof Error ? e.message : String(e);
}

/**
 * The lag detective's state, polled from the agent: every 3 s while recording,
 * otherwise every 15 s to notice a game starting it. Held by the app, so the
 * header, the Performance page and the Games page share one copy. Each
 * start and each report is shown once as a change message.
 */
export function useLagDetective() {
  const notify = useNotify();
  const [status, setStatus] = useState<LagStatus | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  /** The recording state last shown; null until the first answer, which is not announced. */
  const known = useRef<boolean | null>(null);
  /** Goes up with each action, so a poll that was already on its way cannot undo it. */
  const generation = useRef(0);

  const take = useCallback(
    (next: LagStatus, announce: boolean) => {
      const was = known.current;
      known.current = next.recording;
      setStatus(next);
      if (!announce || was === null || was === next.recording) return;
      // Started or stopped on its own: a listed game opened or closed.
      if (next.recording) notify(next.game ? `Recording started: ${gameTitle(next.game)} is running` : "Recording started");
      else notify(`Report ready: ${reportOutcome(next.lastReport)}`);
    },
    [notify],
  );

  const refresh = useCallback(async () => {
    const asked = generation.current;
    try {
      const next = await request<LagStatus>("lag-status");
      if (asked !== generation.current) return;
      take(next, true);
      setError(null);
    } catch (e) {
      if (asked === generation.current) setError(message(e));
    }
  }, [take]);

  const recording = status?.recording ?? false;
  useEffect(() => {
    void refresh();
    const timer = setInterval(() => void refresh(), recording ? 3000 : 15000);
    return () => clearInterval(timer);
  }, [refresh, recording]);

  const act = async (command: "lag-start" | "lag-stop" | "lag-games-set", arg: string | undefined, done: (next: LagStatus) => string) => {
    generation.current++;
    setBusy(true);
    try {
      const next = await request<LagStatus>(command, arg);
      take(next, false);
      setError(null);
      notify(done(next));
    } catch (e) {
      notify(message(e), "warn");
    } finally {
      setBusy(false);
    }
  };

  return {
    status,
    error,
    busy,
    start: () => act("lag-start", undefined, () => "Recording started"),
    stop: () => act("lag-stop", undefined, (next) => `Report ready: ${reportOutcome(next.lastReport)}`),
    /** Saves the shared game list; done is the change message. */
    setGames: (games: string[], done: string) => act("lag-games-set", JSON.stringify(games), () => done),
  };
}

export type LagDetective = ReturnType<typeof useLagDetective>;

/**
 * Seconds since startedAt; 0 when there is none. Ticks on each whole second of
 * the recording, so every clock showing the same recording turns together.
 */
export function useElapsed(startedAt: string | null | undefined) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!startedAt) return;
    const start = new Date(startedAt).getTime();
    let timer = 0;
    const tick = () => {
      const at = Date.now();
      setNow(at);
      timer = window.setTimeout(tick, 1000 - ((((at - start) % 1000) + 1000) % 1000) + 5);
    };
    tick();
    return () => clearTimeout(timer);
  }, [startedAt]);
  return startedAt ? Math.max(0, (now - new Date(startedAt).getTime()) / 1000) : 0;
}

const verdictLabel = { Healthy: "Healthy", NeedsService: "Needs service", Busy: "Too busy to tell", FanFast: "Fan too fast to tell", Unknown: "Unknown" } as const;

/** The idle cooling check. Held by the app, so its result survives folding the section and changing tabs. */
export function useCoolingCheck() {
  const notify = useNotify();
  const [result, setResult] = useState<CoolingCheckResult | null>(null);
  const [checking, setChecking] = useState(false);

  const check = async () => {
    setChecking(true);
    try {
      const next = await request<CoolingCheckResult>("cooling-check", undefined, 30000);
      setResult(next);
      const verdict = verdictLabel[next.verdict].toLowerCase();
      notify(next.verdict === "Busy" ? `Cooling check: ${verdict}. Close heavy apps and check again.` : `Cooling check: ${verdict}`, next.verdict === "Healthy" ? "ok" : "warn");
    } catch (e) {
      notify(message(e), "warn");
    } finally {
      setChecking(false);
    }
  };

  return { result, checking, check };
}

export type CoolingCheck = ReturnType<typeof useCoolingCheck>;

function ShareRow({ label, share, detail }: { label: string; share: number; detail?: string | null }) {
  const tone = share >= 0.3 ? "destructive" : share >= 0.1 ? "warn" : "default";
  return (
    <div className="px-4 py-1.5">
      <div className="mb-1 flex items-baseline justify-between gap-2 text-[13px]">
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
    <div>
      <div className="flex items-center gap-2 border-b px-4 py-2">
        <div className="min-w-0 flex-1">
          <div className="truncate font-medium">{live ? "So far" : report.game ? gameTitle(report.game) : "Last session"}</div>
          <div className="text-muted-foreground text-xs">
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
            <li key={`${finding.cause}-${i}`} className="border-b px-4 py-2 last:border-b-0">
              <div className="flex items-start gap-2">
                <Circle className={cn("mt-1 size-2 shrink-0 fill-current", finding.severity === "high" ? "text-destructive" : finding.severity === "medium" ? "text-warn" : "text-muted-foreground")} />
                <div className="min-w-0">
                  <div className="text-[13px]">{finding.message}</div>
                  <div className="text-muted-foreground mt-0.5 text-xs">{finding.tip}</div>
                </div>
              </div>
            </li>
          ))}
        </ul>
      )}

      {(report.worstMinutes.length > 0 || report.topBackground.length > 0) && (
        <div className="text-muted-foreground space-y-1 border-t px-4 py-2 text-xs">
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
              <span className="text-foreground font-medium">{report.game ? "Busy in the background: " : "Busiest apps: "}</span>
              {report.topBackground.map((p) => `${p.name} ${p.averageCpuPercent}%`).join(", ")}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

/** "eldenring or cs2", "eldenring, cs2 or 3 more", with the names stressed. */
function gameNames(games: string[]) {
  const name = (game: string) => <span className="text-foreground font-medium">{gameTitle(game)}</span>;
  if (games.length === 1) return name(games[0]);
  if (games.length === 2)
    return (
      <>
        {name(games[0])} or {name(games[1])}
      </>
    );
  return (
    <>
      {name(games[0])}, {name(games[1])} or {games.length - 2} more
    </>
  );
}

function LagBody({ lag, onGames }: { lag: LagDetective; onGames: () => void }) {
  const { status, error, busy } = lag;
  const recording = status?.recording ?? false;
  const report = recording ? status?.current : status?.lastReport;
  const games = status?.games ?? [];

  const hint = recording
    ? status?.mode === "auto" && status.game
      ? `Recording while ${gameTitle(status.game)} runs. It stops shortly after the game closes.`
      : "Recording. Play as usual, then press Stop."
    : report
      ? "Press Record before you play again, or let one of your games start it."
      : "Press Record before you play. Afterwards this shows what slowed the game down and how to fix it.";

  return (
    <div className="divide-y">
      <div className="flex items-center gap-3 px-4 py-2.5">
        <div className="text-muted-foreground min-w-0 flex-1 text-xs">
          {hint}
          {recording && !report && " The first readings arrive in a few seconds."}
        </div>
        {status && (
          <Button variant="outline" className="h-7 px-2.5" disabled={busy} onClick={() => void (recording ? lag.stop() : lag.start())}>
            {busy ? (
              <LoaderCircle className="size-3.5 animate-spin" />
            ) : recording ? (
              <Square className="size-3 fill-current" />
            ) : (
              <Circle className="fill-destructive text-destructive size-2.5" />
            )}
            {recording ? "Stop" : "Record"}
          </Button>
        )}
      </div>

      {(status?.gpuError || error) && (
        <div className="text-warn space-y-1 px-4 py-2 text-xs">
          {status?.gpuError && <div>Graphics card readings are missing: {status.gpuError}.</div>}
          {error && <div>Cannot reach the agent: {error}</div>}
        </div>
      )}

      {report && <Report report={report} live={recording} />}

      {status && (
        <button onClick={onGames} className="focus-inset hover:bg-accent/40 flex w-full items-center gap-2 px-4 py-2 text-left transition-colors">
          <span className="text-muted-foreground min-w-0 flex-1 text-xs">
            {games.length > 0 ? (
              <>
                Records on its own while {gameNames(games)} runs
              </>
            ) : (
              "Add your games to record them on their own"
            )}
          </span>
          <span className="text-brand inline-flex shrink-0 items-center text-xs font-medium">
            Games
            <ChevronRight className="size-3.5" aria-hidden />
          </span>
        </button>
      )}
    </div>
  );
}

function lagSummary(lag: LagDetective, elapsed: number): React.ReactNode {
  const status = lag.status;
  if (!status) return lag.error ? "Cannot reach the agent" : "Loading…";
  if (status.recording)
    return (
      <span className="inline-flex items-center gap-1.5">
        <span aria-hidden className="bg-destructive size-1.5 shrink-0 animate-pulse rounded-full" />
        <span className="tabular-nums">Recording {clock(elapsed)}</span>
        <span>· {status.mode === "auto" && status.game ? gameTitle(status.game) : "until you stop it"}</span>
      </span>
    );
  const last = status.lastReport;
  if (last) return `Last: ${last.game ? gameTitle(last.game) : "session"} · ${duration(last.totalSeconds)} · ${reportOutcome(last)}`;
  return status.games.length ? "Waiting for one of your games" : "Not used yet";
}

function CoolingBody({ cooling }: { cooling: CoolingCheck }) {
  const { result, checking } = cooling;
  const variant = result?.verdict === "Healthy" ? "ok" : result?.verdict === "NeedsService" ? "destructive" : "secondary";

  return (
    <div className="divide-y">
      <div className="flex items-center gap-3 px-4 py-2.5">
        <div className="text-muted-foreground min-w-0 flex-1 text-xs">Shows whether the fans and thermal paste need service. Close games and heavy apps first; it takes a few seconds.</div>
        <Button variant="outline" className="h-7 px-2.5" disabled={checking} onClick={() => void cooling.check()}>
          {checking && <LoaderCircle className="size-3.5 animate-spin" />}
          {checking ? "Checking" : result ? "Check again" : "Check"}
        </Button>
      </div>
      {result && (
        <div className="space-y-1 px-4 py-2.5">
          <div className="flex flex-wrap items-center gap-1.5">
            <Badge variant={variant}>{verdictLabel[result.verdict]}</Badge>
            <span className="text-muted-foreground text-xs tabular-nums">{coolingReadings(result)}</span>
          </div>
          <div className="text-[13px]">{result.message}</div>
          {result.tip && <div className="text-muted-foreground text-xs">{result.tip}</div>}
        </div>
      )}
    </div>
  );
}

function coolingReadings(result: CoolingCheckResult) {
  return [
    result.cpuTemperatureC != null ? `CPU ${Math.round(result.cpuTemperatureC)} °C` : null,
    result.gpuTemperatureC != null ? `GPU ${Math.round(result.gpuTemperatureC)} °C` : null,
    result.cpuBusyPercent != null ? `CPU ${Math.round(result.cpuBusyPercent)}% busy` : null,
    result.fanRpm != null ? `Fan ${result.fanRpm.toLocaleString("en-US")} rpm` : null,
  ]
    .filter(Boolean)
    .join(" · ");
}

function coolingSummary(cooling: CoolingCheck): React.ReactNode {
  if (cooling.checking) return "Checking…";
  const result = cooling.result;
  if (!result) return "Not checked yet";
  const cpu = result.cpuTemperatureC != null ? ` · CPU ${Math.round(result.cpuTemperatureC)} °C` : "";
  return (
    <>
      <span className={cn(result.verdict === "Healthy" ? "text-ok" : result.verdict === "NeedsService" && "text-warn")}>{verdictLabel[result.verdict]}</span>
      {cpu}
    </>
  );
}

export type DiagnosticsGroup = "lag" | "cooling";

/** The lag detective and the cooling check, folded at the end of the Performance page. */
export function Diagnostics({
  lag,
  cooling,
  open,
  onOpen,
  onGames,
}: {
  lag: LagDetective;
  cooling: CoolingCheck;
  open: DiagnosticsGroup[];
  onOpen: (open: DiagnosticsGroup[]) => void;
  onGames: () => void;
}) {
  const elapsed = useElapsed(lag.status?.recording ? lag.status.startedAt : null);
  const group = (id: DiagnosticsGroup) => ({
    open: open.includes(id),
    onToggle: () => onOpen(open.includes(id) ? open.filter((g) => g !== id) : [...open, id]),
  });

  return (
    <>
      <Collapsible id="lag-detective" icon={<Activity />} title="Lag detective" summary={lagSummary(lag, elapsed)} {...group("lag")}>
        <LagBody lag={lag} onGames={onGames} />
      </Collapsible>
      <Collapsible icon={<Thermometer />} title="Cooling health" summary={coolingSummary(cooling)} {...group("cooling")}>
        <CoolingBody cooling={cooling} />
      </Collapsible>
    </>
  );
}
