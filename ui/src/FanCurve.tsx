import { Fan, LoaderCircle, RotateCcw } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { Button, Section } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { Run } from "@/lib/controls";
import type { FanCurveStatus, FirmwareState, FirmwareWriteResult } from "@/lib/types";
import { cn } from "@/lib/utils";

/** Bottom of the chart's scale. Every factory speed is above it. */
const floor = 30;

/** Starting points. They only move the sliders; nothing is written until Apply. */
const presets: { label: string; speeds: number[] }[] = [
  { label: "Mild", speeds: [40, 45, 50, 60, 68, 76] },
  { label: "Cooler", speeds: [45, 50, 58, 68, 76, 85] },
  { label: "Coolest", speeds: [60, 68, 76, 85, 92, 100] },
];

const same = (a: number[] | null | undefined, b: number[] | null | undefined) => !!a && !!b && a.join() === b.join();

/** Moves one step and takes its neighbours along, so the speeds never fall as the temperature rises. */
function moveStep(speeds: number[], index: number, value: number, factory: number[], max: number) {
  const next = Math.min(max, Math.max(factory[index], value));
  return speeds.map((speed, i) => (i === index ? next : i > index ? Math.max(speed, next) : Math.max(factory[i], Math.min(speed, next))));
}

/** The speeds as one line of steps, in a box of one unit per step wide and 100 high. */
function stairs(speeds: number[], max: number) {
  const y = (speed: number) => 100 - ((speed - floor) / (max - floor)) * 100;
  return speeds.map((speed, i) => `${i === 0 ? "M0," : "V"}${y(speed).toFixed(2)}H${i + 1}`).join("");
}

/**
 * The curve: the factory speeds as a grey block, the chosen ones as the line above
 * it. Every step is a slider under the drawing, so it can be dragged anywhere in its
 * column or moved with the arrow keys.
 */
function CurveChart({
  curve,
  speeds,
  disabled,
  onGrab,
  onMove,
}: {
  curve: FanCurveStatus;
  speeds: number[];
  disabled: boolean;
  /** True when a drag starts, false when it ends. */
  onGrab: (held: boolean) => void;
  onMove: (index: number, value: number) => void;
}) {
  const max = curve.maxSpeed;
  const at = (speed: number) => `${((speed - floor) / (max - floor)) * 100}%`;
  const ticks = [40, 60, 80, 100].filter((tick) => tick <= max);
  const box = `0 0 ${speeds.length} 100`;
  return (
    <div className="flex min-h-[230px] flex-1 gap-2">
      <div className="text-muted-foreground relative mb-6 w-8 shrink-0 text-right text-[11px] tabular-nums" aria-hidden>
        {ticks.map((tick) => (
          <span key={tick} className="absolute right-0 translate-y-1/2 leading-none" style={{ bottom: at(tick) }}>
            {tick}%
          </span>
        ))}
      </div>
      <div className="flex min-w-0 flex-1 flex-col">
        <div role="group" aria-label="Fan speeds" className={cn("relative flex-1", disabled && "opacity-60")}>
          <svg viewBox={box} preserveAspectRatio="none" className="absolute inset-0 size-full overflow-visible" aria-hidden>
            {ticks.map((tick) => (
              <line key={tick} x1={0} x2={speeds.length} y1={100 - ((tick - floor) / (max - floor)) * 100} y2={100 - ((tick - floor) / (max - floor)) * 100} className="stroke-border" strokeWidth={1} vectorEffect="non-scaling-stroke" />
            ))}
            <path d={`${stairs(speeds, max)}V100H0Z`} className="fill-brand/20" />
            <path d={`${stairs(curve.factory, max)}V100H0Z`} className="fill-muted" />
            <path d={stairs(speeds, max)} fill="none" className="stroke-brand" strokeWidth={2.5} strokeLinejoin="round" vectorEffect="non-scaling-stroke" />
          </svg>
          <div className="absolute inset-0 grid" style={{ gridTemplateColumns: `repeat(${speeds.length}, minmax(0, 1fr))` }}>
            {speeds.map((speed, i) => {
              const from = curve.temperatures[i];
              const label = from === 0 ? "Fan speed when cool" : `Fan speed from ${from} °C`;
              return (
                <div key={from} className="fan-step group relative rounded-md">
                  <span className="pointer-events-none absolute inset-x-0 text-center font-semibold tabular-nums" style={{ bottom: `calc(${at(speed)} + 11px)` }} aria-hidden>
                    {speed}%
                  </span>
                  <span
                    className="border-brand bg-card pointer-events-none absolute left-1/2 size-3.5 -translate-x-1/2 translate-y-1/2 rounded-full border-[2.5px] transition-transform group-hover:scale-125"
                    style={{ bottom: at(speed) }}
                    aria-hidden
                  />
                  <input
                    type="range"
                    aria-label={label}
                    aria-valuetext={`${speed} percent, factory ${curve.factory[i]} percent`}
                    title={`${label}: ${speed}% (factory ${curve.factory[i]}%)`}
                    min={floor}
                    max={max}
                    value={speed}
                    disabled={disabled}
                    onPointerDown={() => onGrab(true)}
                    onPointerUp={() => onGrab(false)}
                    onPointerCancel={() => onGrab(false)}
                    onChange={(e) => onMove(i, Number(e.target.value))}
                    className="absolute inset-0 m-0 h-full w-full opacity-0 enabled:cursor-ns-resize"
                  />
                </div>
              );
            })}
          </div>
        </div>
        <div className="text-muted-foreground grid h-6 items-end text-center text-xs tabular-nums" style={{ gridTemplateColumns: `repeat(${speeds.length}, minmax(0, 1fr))` }} aria-hidden>
          {speeds.map((_, i) => (
            <span key={i}>{curve.temperatures[i] === 0 ? "Cool" : `${curve.temperatures[i]} °C`}</span>
          ))}
        </div>
      </div>
    </div>
  );
}

/**
 * The custom fan curve, on the Performance page. Off until Apply is clicked. The
 * agent checks every speed again and has the final say.
 */
export function FanCurve({ state, busy, run }: { state: FirmwareState; busy: string | null; run: Run }) {
  const [curve, setCurve] = useState<FanCurveStatus | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [draft, setDraft] = useState<number[] | null>(null);
  // The speeds when a drag started, so a neighbour it pushed comes back when the drag does.
  const dragFrom = useRef<number[] | null>(null);

  // Read again after every change made here and whenever the firmware's fan mode moves.
  useEffect(() => {
    if (busy) return;
    let current = true;
    request<FanCurveStatus | null>("fan-curve", undefined, 30_000).then(
      (next) => {
        if (!current) return;
        setCurve(next);
        setFailed(next ? next.error : "No answer about the fan curve.");
      },
      (e: unknown) => current && setFailed(e instanceof Error ? e.message : String(e)),
    );
    return () => {
      current = false;
    };
  }, [busy, state.fanMode, state.performanceMode]);

  const running = !!curve?.on && same(curve.live, curve.saved);
  const foreign = curve?.table === "unknown" ? curve.live : null;
  const lost = !!curve?.available && !!curve.saved && !running && !foreign;
  const orphan = !!curve?.on && !curve.saved && !foreign;
  const summary = !curve
    ? failed
      ? "Not available"
      : "…"
    : !curve.available
      ? "Not read"
      : foreign
        ? "Set by another program"
        : lost
          ? "Not running"
          : orphan
            ? "On, not saved"
            : running
              ? "On"
              : "Off";
  const warn = !!foreign || lost || orphan;

  const shown = draft ?? curve?.saved ?? curve?.factory ?? [];
  const writing = busy === "fan-curve";

  /** The six speeds, or null for automatic. */
  const send = async (speeds: number[] | null) => {
    // Two writes, each read back, with half a second between the laptop's firmware calls.
    const result = await request<FirmwareWriteResult>("fan-curve-set", speeds?.join() ?? "off", 30_000);
    if (!result.applied) return result.message;
    // The agent read this back; show it now rather than the old speeds until the next read.
    setCurve((now) => now && { ...now, saved: speeds, live: speeds ?? now.factory, on: speeds !== null, table: speeds ? "control-deck" : "factory" });
    setDraft(null);
    return null;
  };

  return (
    <Section
      icon={<Fan />}
      title="Fan curve"
      aside={<span className={cn(warn ? "text-warn" : running && "text-ok")}>{summary}</span>}
      className="flex min-w-0 flex-col"
    >
      <div className="flex flex-1 flex-col gap-3">
        {failed && <div className="text-warn text-xs">{failed}</div>}
        {curve && (
          <>
            <div className="text-muted-foreground text-xs">
              Your own fan speed for each CPU temperature. Drag a step up for a cooler, louder laptop. Grey is the factory speed, and no step can go below it.
            </div>

            {foreign && (
              <div className="text-warn text-xs">
                The laptop holds fan speeds Control Deck did not set ({foreign.join(", ")}%), perhaps from MSI Center. Choose Back to automatic first. That replaces them with the factory speeds.
              </div>
            )}
            {lost && <div className="text-warn text-xs">Your curve is saved, but the fan is not following it. Apply it again, or go back to automatic.</div>}
            {orphan && <div className="text-warn text-xs">The fan follows a curve that is not saved here. Apply one, or go back to automatic.</div>}

            <CurveChart
              curve={curve}
              speeds={shown}
              disabled={busy !== null}
              onGrab={(held) => (dragFrom.current = held ? shown : null)}
              onMove={(i, value) => setDraft(moveStep(dragFrom.current ?? shown, i, value, curve.factory, curve.maxSpeed))}
            />

            <div className="text-muted-foreground text-xs" aria-live="polite">
              {writing ? (
                "Writing and checking. This takes up to 10 seconds."
              ) : (
                <>
                  Each speed applies from its temperature up. The CPU is at {state.cpuTemperatureC}
                  {"\u00a0"}°C now. Kept after a restart, sleep or a mode change; Cooler Boost still runs the fan at full speed.
                </>
              )}
            </div>

            <div className="flex flex-wrap items-center gap-x-2 gap-y-2">
              <div className="flex items-center gap-1.5" role="group" aria-label="Starting points">
                <span className="text-muted-foreground mr-0.5 text-xs whitespace-nowrap">Start from</span>
                {[{ label: "Factory", speeds: curve.factory }, ...presets].map((preset) => (
                  <Button
                    key={preset.label}
                    variant="outline"
                    aria-pressed={same(shown, preset.speeds)}
                    className={cn("h-7 px-2", same(shown, preset.speeds) && "border-brand text-brand")}
                    disabled={busy !== null}
                    onClick={() => setDraft(preset.speeds)}
                  >
                    {preset.label}
                  </Button>
                ))}
              </div>
              <div className="ml-auto flex items-center gap-2">
                <Button
                  variant="outline"
                  disabled={busy !== null || !curve.available || (!curve.on && !curve.saved && curve.table === "factory")}
                  onClick={() => void run("fan-curve", () => send(null), "The fan is back on automatic")}
                >
                  <RotateCcw className="size-3.5" />
                  Back to automatic
                </Button>
                <Button
                  variant="primary"
                  disabled={busy !== null || !curve.available || !!foreign || same(shown, curve.factory) || (running && same(shown, curve.saved))}
                  title={same(shown, curve.factory) ? "Raise a speed above factory first" : undefined}
                  onClick={() => void run("fan-curve", () => send(shown), "The fan follows your curve")}
                >
                  {writing && <LoaderCircle className="size-3.5 animate-spin" />}
                  Apply
                </Button>
              </div>
            </div>
          </>
        )}
      </div>
    </Section>
  );
}
