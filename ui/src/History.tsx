import { Activity } from "lucide-react";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Section, Tabs } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { HistoryReport, HistorySample, StatusReport } from "@/lib/types";
import { cn } from "@/lib/utils";

// Live graphs of the agent's last ten minutes, in place of MSI Center's Monitor.
// Polled only while a graph is on screen and the window is open. Only the two
// graphs that show the graphics card's power and load ask the agent to read it,
// so the card can sleep while the others are open.

export type GraphKind = "temp" | "speed" | "fan" | "gpu" | "load";

const POLL_MS = 2000;

interface Line {
  label: string;
  pick: (s: HistorySample) => number | null;
  /** Text colour class; the line and its dot use currentColor. */
  tone: string;
}

interface Graph {
  tab: string;
  unit: string;
  lines: Line[];
  /** The y range shown at least; it grows to fit the data. */
  floor: [number, number];
  /** Rounds the top of the range up to a multiple of this. */
  step: number;
  digits: number;
  /** A dashed reference line, for example where a temperature counts as hot. */
  mark?: { at: number; label: string };
  empty: string;
}

const cpuTone = "text-brand";
const gpuTone = "text-[oklch(0.56_0.2_330)] dark:text-[oklch(0.76_0.16_330)]";

const graphs: Record<GraphKind, Graph> = {
  temp: {
    tab: "Temp",
    unit: "°C",
    lines: [
      { label: "CPU", pick: (s) => s.cpuTemperatureC, tone: cpuTone },
      { label: "GPU", pick: (s) => s.gpuTemperatureC, tone: gpuTone },
    ],
    floor: [40, 100],
    step: 10,
    digits: 0,
    mark: { at: 90, label: "90 hot" },
    empty: "The firmware has not reported temperatures yet.",
  },
  speed: {
    tab: "Speed",
    unit: "GHz",
    lines: [{ label: "CPU", pick: (s) => s.cpuSpeedGhz, tone: cpuTone }],
    floor: [0, 5],
    step: 1,
    digits: 1,
    empty: "Windows has not reported the CPU speed yet.",
  },
  fan: {
    tab: "Fan",
    unit: "rpm",
    lines: [{ label: "Fan", pick: (s) => s.fanRpm, tone: cpuTone }],
    floor: [0, 6000],
    step: 1000,
    digits: 0,
    empty: "The firmware has not reported the fan yet.",
  },
  gpu: {
    tab: "GPU W",
    unit: "W",
    lines: [{ label: "GPU", pick: (s) => s.gpuPowerW, tone: gpuTone }],
    floor: [0, 40],
    step: 10,
    digits: 1,
    empty: "Read only while this graph is open; the first readings take a few seconds.",
  },
  load: {
    tab: "Load",
    unit: "%",
    lines: [
      { label: "CPU", pick: (s) => s.cpuLoadPercent, tone: cpuTone },
      { label: "GPU", pick: (s) => s.gpuLoadPercent, tone: gpuTone },
    ],
    floor: [0, 100],
    step: 10,
    digits: 0,
    empty: "No load readings yet.",
  },
};

function usePageVisible() {
  const [visible, setVisible] = useState(() => document.visibilityState === "visible");
  useEffect(() => {
    const update = () => setVisible(document.visibilityState === "visible");
    document.addEventListener("visibilitychange", update);
    return () => document.removeEventListener("visibilitychange", update);
  }, []);
  return visible;
}

function useHistory(readGpu: boolean) {
  const visible = usePageVisible();
  const [report, setReport] = useState<HistoryReport | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setReport(await request<HistoryReport>("history", readGpu ? undefined : "no-gpu"));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [readGpu]);

  useEffect(() => {
    if (!visible) return;
    void load();
    const timer = setInterval(() => void load(), POLL_MS);
    return () => clearInterval(timer);
  }, [visible, load]);

  return { report, error };
}

const format = (value: number | null, digits: number) =>
  value == null ? "—" : digits === 0 ? Math.round(value).toLocaleString("en-US") : value.toFixed(digits);

/** Minutes and seconds before now, such as "-3:20". */
function ago(ms: number) {
  const seconds = Math.max(0, Math.round(ms / 1000));
  return `-${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
}

const windowOf = (report: HistoryReport | null) => (report ? report.capacity * report.intervalSeconds * 1000 : 600_000);

/** The chart, or what stands in its place until the first readings arrive. */
function ChartOrNote({ kind, report, error, height }: { kind: GraphKind; report: HistoryReport | null; error: string | null; height: string }) {
  if (report) return <Chart key={kind} graph={graphs[kind]} samples={report.samples} windowMs={windowOf(report)} note={kind === "gpu" ? report.gpuError : null} height={height} />;
  return (
    <div className="text-muted-foreground flex items-center justify-center text-xs" style={{ height: `calc(${height} + 90px)` }}>
      {error ? `Cannot read the history: ${error}` : "Reading…"}
    </div>
  );
}

/** The last ten minutes of temperatures, CPU speed, fan, GPU power and load. Read-only. */
export function LiveGraphs() {
  const [kind, setKind] = useState<GraphKind>("temp");
  const { report, error } = useHistory(kind === "gpu" || kind === "load");

  return (
    <Section icon={<Activity />} title="History" aside={`Last ${Math.round(windowOf(report) / 60_000)} min`}>
      <Tabs label="Graph" value={kind} onChange={setKind} items={(Object.keys(graphs) as GraphKind[]).map((value) => ({ value, label: graphs[value].tab }))} />
      <ChartOrNote kind={kind} report={report} error={error} height="200px" />
    </Section>
  );
}

export function tempTone(celsius: number) {
  if (celsius >= 90) return "text-destructive";
  if (celsius >= 80) return "text-warn";
  return undefined;
}

/** Home's main card: the readings now, each opening its own graph underneath. */
export function Readings({ status }: { status: StatusReport }) {
  const [kind, setKind] = useState<GraphKind>("temp");
  const { report, error } = useHistory(false);
  const state = status.firmware.state;
  const speed = status.cpu?.speedMhz;

  const tiles: { kind: GraphKind; label: string; value: string; unit: string; tone?: string; bar: string }[] = [
    { kind: "temp", label: "CPU", value: state ? String(state.cpuTemperatureC) : "—", unit: "°C", tone: state ? tempTone(state.cpuTemperatureC) : undefined, bar: cpuTone },
    { kind: "temp", label: "GPU", value: state ? String(state.gpuTemperatureC) : "—", unit: "°C", tone: state ? tempTone(state.gpuTemperatureC) : undefined, bar: gpuTone },
    { kind: "fan", label: state?.coolerBoost ? "Fan, boosting" : "Fan", value: state ? state.fanRpm.toLocaleString("en-US") : "—", unit: "rpm", bar: cpuTone },
    { kind: "speed", label: "CPU speed", value: speed != null ? (speed / 1000).toFixed(1) : "—", unit: "GHz", bar: cpuTone },
  ];

  return (
    <section aria-label="Readings" className="bg-card flex min-w-0 flex-col overflow-hidden rounded-xl border shadow-sm">
      <div role="group" aria-label="Choose the graph" className="grid shrink-0 grid-cols-4 divide-x border-b">
        {tiles.map((tile) => (
          <button
            key={tile.label}
            aria-pressed={kind === tile.kind}
            onClick={() => setKind(tile.kind)}
            className={cn("focus-inset relative min-w-0 px-3 py-3 xl:px-4 text-left transition-colors", kind === tile.kind ? "bg-accent/40" : "hover:bg-accent/30")}
          >
            <span className="text-muted-foreground block truncate text-xs">{tile.label}</span>
            <span className={cn("mt-1 block text-[21px] xl:text-[25px] leading-none font-semibold whitespace-nowrap tabular-nums", tile.tone)}>
              {tile.value}
              <span className="text-muted-foreground ml-1 text-[13px] font-normal">{tile.unit}</span>
            </span>
            {kind === tile.kind && <span aria-hidden className={cn("absolute inset-x-0 bottom-0 h-0.5 bg-current", tile.bar)} />}
          </button>
        ))}
      </div>
      <div className="flex-1 px-4 pt-1 pb-3">
        <ChartOrNote kind={kind} report={report} error={error} height="clamp(290px, 42vh, 520px)" />
      </div>
    </section>
  );
}

const W = 300;
const H = 100;

function Chart({ graph, samples, windowMs, note, height }: { graph: Graph; samples: HistorySample[]; windowMs: number; note: string | null; height: string }) {
  const [hover, setHover] = useState<number | null>(null);

  const points = useMemo(() => samples.map((s) => ({ t: Date.parse(s.at), s })), [samples]);
  const end = points.length ? points[points.length - 1].t : Date.now();
  const start = end - windowMs;

  const values = graph.lines.flatMap((line) => points.map((p) => line.pick(p.s)).filter((v): v is number => v != null));
  const low = Math.min(graph.floor[0], ...values.map((v) => Math.floor(v / graph.step) * graph.step));
  const high = Math.max(graph.floor[1], ...values.map((v) => Math.ceil(v / graph.step) * graph.step));
  const x = (t: number) => ((t - start) / windowMs) * W;
  const y = (v: number) => H - ((v - low) / (high - low || 1)) * H;

  // A gap longer than a few sample spacings (agent restart, sleep, GPU not read) breaks the line.
  const spacing = points.length > 1 ? (points[points.length - 1].t - points[0].t) / (points.length - 1) : 2000;
  const paths = graph.lines.map((line) => {
    let d = "";
    let fill = "";
    let previous: number | null = null;
    for (const p of points) {
      const v = line.pick(p.s);
      if (v == null || p.t < start) {
        previous = null;
        continue;
      }
      const joined: boolean = previous !== null && p.t - previous <= spacing * 3 + 1000;
      const at = `${x(p.t).toFixed(1)},${y(v).toFixed(1)}`;
      d += (joined ? "L" : "M") + at;
      // The same line, closed down to the bottom edge, for the light fill under it.
      fill += joined ? `L${at}` : `${fill ? `V${H}Z` : ""}M${x(p.t).toFixed(1)},${H}L${at}`;
      previous = p.t;
    }
    return { d, fill: fill && `${fill}V${H}Z` };
  });

  const shown = hover !== null ? points[hover] : points[points.length - 1];
  const stats = graph.lines.map((line) => {
    const list = points.map((p) => line.pick(p.s)).filter((v): v is number => v != null);
    return list.length ? { avg: list.reduce((a, b) => a + b, 0) / list.length, max: Math.max(...list) } : null;
  });

  const onMove = (event: React.PointerEvent<HTMLDivElement>) => {
    if (!points.length) return;
    const box = event.currentTarget.getBoundingClientRect();
    const t = start + ((event.clientX - box.left) / box.width) * windowMs;
    let best = 0;
    points.forEach((p, i) => {
      if (Math.abs(p.t - t) < Math.abs(points[best].t - t)) best = i;
    });
    setHover(best);
  };

  const ticks = [high, (high + low) / 2, low];
  const hasData = values.length > 0;

  return (
    <div className="mt-2.5">
      <div className="mb-1.5 flex items-baseline gap-3 text-xs" aria-live="off">
        {graph.lines.map((line) => (
          <span key={line.label} className="flex items-baseline gap-1.5">
            <span aria-hidden className={cn("size-2 self-center rounded-full bg-current", line.tone)} />
            <span className="text-muted-foreground">{line.label}</span>
            <span className="text-[15px] leading-none font-semibold tabular-nums">{format(shown ? line.pick(shown.s) : null, graph.digits)}</span>
            <span className="text-muted-foreground text-[11px]">{graph.unit}</span>
          </span>
        ))}
        <span className="text-muted-foreground ml-auto text-[11px] tabular-nums">{hover !== null && shown ? ago(end - shown.t) : "now"}</span>
      </div>

      <div className="flex gap-1.5">
        <div className="text-muted-foreground flex w-7 shrink-0 flex-col justify-between text-right text-[11px] leading-none tabular-nums" style={{ height }} aria-hidden>
          {ticks.map((tick) => (
            <span key={tick}>{format(tick, graph.step < 1 ? 1 : 0)}</span>
          ))}
        </div>
        <div
          className="relative min-w-0 flex-1 touch-none"
          style={{ height }}
          onPointerMove={onMove}
          onPointerLeave={() => setHover(null)}
          role="img"
          aria-label={graph.lines
            .map((line, i) => `${line.label} now ${format(points.length ? line.pick(points[points.length - 1].s) : null, graph.digits)} ${graph.unit}${stats[i] ? `, average ${format(stats[i]!.avg, graph.digits)}, peak ${format(stats[i]!.max, graph.digits)}` : ""}`)
            .join("; ")}
        >
          <svg viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" className="absolute inset-0 size-full overflow-visible">
            {ticks.map((tick) => (
              <line key={tick} x1={0} x2={W} y1={y(tick)} y2={y(tick)} className="stroke-border" strokeWidth={1} vectorEffect="non-scaling-stroke" />
            ))}
            {graph.mark && graph.mark.at > low && graph.mark.at < high && (
              <line x1={0} x2={W} y1={y(graph.mark.at)} y2={y(graph.mark.at)} className="stroke-destructive/60" strokeWidth={1} strokeDasharray="3 3" vectorEffect="non-scaling-stroke" />
            )}
            {graph.lines.map((line, i) => (
              <path key={line.label} d={paths[i].fill} fill="currentColor" className={cn("opacity-[0.08]", line.tone)} />
            ))}
            {graph.lines.map((line, i) => (
              <path key={line.label} d={paths[i].d} fill="none" stroke="currentColor" strokeWidth={1.75} strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke" className={line.tone} />
            ))}
            {hover !== null && shown && (
              <line x1={x(shown.t)} x2={x(shown.t)} y1={0} y2={H} className="stroke-muted-foreground/60" strokeWidth={1} vectorEffect="non-scaling-stroke" />
            )}
          </svg>
          {graph.mark && graph.mark.at > low && graph.mark.at < high && (
            <span className="text-destructive/80 pointer-events-none absolute left-1 text-[11px] leading-none" style={{ top: `calc(${(y(graph.mark.at) / H) * 100}% - 11px)` }}>
              {graph.mark.label}
            </span>
          )}
          {!hasData && (
            <div className="text-muted-foreground absolute inset-0 flex items-center justify-center px-4 text-center text-xs">{note ?? graph.empty}</div>
          )}
        </div>
      </div>

      <div className="text-muted-foreground mt-1 flex justify-between pl-[34px] text-[11px] tabular-nums" aria-hidden>
        <span>-{Math.round(windowMs / 60_000)} min</span>
        <span>-{Math.round(windowMs / 120_000)} min</span>
        <span>now</span>
      </div>

      {hasData && (
        <div className="text-muted-foreground mt-2 flex flex-wrap gap-x-3 gap-y-0.5 border-t pt-2 text-xs tabular-nums">
          {graph.lines.map((line, i) =>
            stats[i] ? (
              <span key={line.label}>
                {graph.lines.length > 1 && `${line.label} `}avg {format(stats[i]!.avg, graph.digits)} · peak{" "}
                <span className="text-foreground font-medium">{format(stats[i]!.max, graph.digits)}</span> {graph.unit}
              </span>
            ) : null,
          )}
        </div>
      )}
    </div>
  );
}
