import { ChevronDown, LoaderCircle, RotateCcw } from "lucide-react";
import { useEffect, useId, useRef, useState } from "react";
import { Button } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { Run } from "@/lib/controls";
import type { FanCurveStatus, FirmwareState, FirmwareWriteResult } from "@/lib/types";
import { cn } from "@/lib/utils";

/** Bottom of the sliders' scale. Every factory speed is above it. */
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

/** One step: the factory speed as a grey block, the chosen speed as the line above it. */
function Step({
  from,
  factory,
  max,
  value,
  disabled,
  onGrab,
  onChange,
}: {
  from: number;
  factory: number;
  max: number;
  value: number;
  disabled: boolean;
  /** True when a drag starts, false when it ends. */
  onGrab: (held: boolean) => void;
  onChange: (value: number) => void;
}) {
  const height = (speed: number) => `${((speed - floor) / (max - floor)) * 100}%`;
  const label = from === 0 ? "Fan speed when cool" : `Fan speed from ${from} °C`;
  return (
    <div className="flex min-w-0 flex-1 flex-col items-center gap-1">
      <span className="text-[11.5px] font-semibold tabular-nums">{value}%</span>
      <div className={cn("fan-step bg-muted relative h-28 w-full overflow-hidden rounded-md", disabled && "opacity-60")}>
        <div className="bg-brand/35 absolute inset-x-0" style={{ bottom: height(factory), top: `calc(100% - ${height(value)})` }} />
        <div className="bg-muted-foreground/35 absolute inset-x-0 bottom-0" style={{ height: height(factory) }} />
        <div className="bg-brand absolute inset-x-0 h-[3px] translate-y-1/2" style={{ bottom: height(value) }} />
        <input
          type="range"
          aria-label={label}
          aria-valuetext={`${value} percent, factory ${factory} percent`}
          title={`${label}: ${value}% (factory ${factory}%)`}
          min={floor}
          max={max}
          value={value}
          disabled={disabled}
          onPointerDown={() => onGrab(true)}
          onPointerUp={() => onGrab(false)}
          onPointerCancel={() => onGrab(false)}
          onChange={(e) => onChange(Number(e.target.value))}
          className="absolute inset-0 m-0 h-full w-full opacity-0 enabled:cursor-ns-resize"
        />
      </div>
      <span className="text-muted-foreground text-[10.5px] whitespace-nowrap tabular-nums">{from === 0 ? "Cool" : `${from} °C`}</span>
    </div>
  );
}

/**
 * The custom fan curve, folded under Cooling. Off until Apply is clicked. The
 * agent checks every speed again and has the final say.
 */
export function FanCurve({ state, busy, run }: { state: FirmwareState; busy: string | null; run: Run }) {
  const [curve, setCurve] = useState<FanCurveStatus | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [draft, setDraft] = useState<number[] | null>(null);
  const [open, setOpen] = useState(false);
  // The speeds when a drag started, so a neighbour it pushed comes back when the drag does.
  const dragFrom = useRef<number[] | null>(null);
  const id = useId();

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
    <div className="-mx-3 mt-3 -mb-3 border-t">
      <button aria-expanded={open} aria-controls={id} onClick={() => setOpen(!open)} className="focus-inset hover:bg-accent/40 flex w-full items-center gap-2 px-3 py-2 text-left transition-colors">
        <span className="flex-1 font-medium">Fan curve</span>
        <span className={cn("text-[11px]", warn ? "text-warn" : running ? "text-ok" : "text-muted-foreground")}>{summary}</span>
        <ChevronDown className={cn("text-muted-foreground size-3.5 shrink-0 transition-transform", open && "rotate-180")} aria-hidden />
      </button>

      {open && (
        <div id={id} className="enter flex flex-col gap-2.5 border-t px-3 py-2.5">
          {failed && <div className="text-warn text-[11px]">{failed}</div>}
          {curve && (
            <>
              <div className="text-muted-foreground text-[11px]">
                Your own fan speed for each CPU temperature. Grey is the factory speed, and no step can go below it. Higher is cooler and louder.
              </div>

              {foreign && (
                <div className="text-warn text-[11px]">
                  The laptop holds fan speeds Control Deck did not set ({foreign.join(", ")}%), perhaps from MSI Center. Choose Back to automatic first. That replaces them with the factory speeds.
                </div>
              )}
              {lost && <div className="text-warn text-[11px]">Your curve is saved, but the fan is not following it. Apply it again, or go back to automatic.</div>}
              {orphan && <div className="text-warn text-[11px]">The fan follows a curve that is not saved here. Apply one, or go back to automatic.</div>}

              <div role="group" aria-label="Fan speeds" className="flex gap-1.5">
                {shown.map((speed, i) => (
                  <Step
                    key={curve.temperatures[i]}
                    from={curve.temperatures[i]}
                    factory={curve.factory[i]}
                    max={curve.maxSpeed}
                    value={speed}
                    disabled={busy !== null}
                    onGrab={(held) => (dragFrom.current = held ? shown : null)}
                    onChange={(value) => setDraft(moveStep(dragFrom.current ?? shown, i, value, curve.factory, curve.maxSpeed))}
                  />
                ))}
              </div>

              <div className="text-muted-foreground text-[11px]">
                Each speed applies from its temperature up, so the last one is used at {curve.temperatures.at(-1)}{"\u00a0"}°C and above. The CPU is at {state.cpuTemperatureC}{"\u00a0"}°C now.
              </div>

              <div className="flex items-center gap-1" role="group" aria-label="Starting points">
                <span className="text-muted-foreground mr-1 text-[11px]">Start from</span>
                {[{ label: "Factory", speeds: curve.factory }, ...presets].map((preset) => (
                  <Button
                    key={preset.label}
                    variant="outline"
                    aria-pressed={same(shown, preset.speeds)}
                    className={cn("h-6 flex-1 px-1.5 text-[11px]", same(shown, preset.speeds) && "border-brand text-brand")}
                    disabled={busy !== null}
                    onClick={() => setDraft(preset.speeds)}
                  >
                    {preset.label}
                  </Button>
                ))}
              </div>

              <div className="flex items-center gap-2">
                <Button
                  variant="outline"
                  className="flex-1"
                  disabled={busy !== null || !curve.available || !!foreign || same(shown, curve.factory) || (running && same(shown, curve.saved))}
                  title={same(shown, curve.factory) ? "Raise a speed above factory first" : undefined}
                  onClick={() => void run("fan-curve", () => send(shown), "The fan follows your curve")}
                >
                  {writing && <LoaderCircle className="size-3.5 animate-spin" />}
                  Apply
                </Button>
                <Button
                  variant="outline"
                  className="flex-1"
                  disabled={busy !== null || !curve.available || (!curve.on && !curve.saved && curve.table === "factory")}
                  onClick={() => void run("fan-curve", () => send(null), "The fan is back on automatic")}
                >
                  <RotateCcw className="size-3.5" />
                  Back to automatic
                </Button>
              </div>

              <div className="text-muted-foreground text-[11px]" aria-live="polite">
                {writing
                  ? "Writing and checking. This takes up to 10 seconds."
                  : "Kept after a restart, sleep or a mode change. Cooler Boost still runs the fan at full speed when it is on."}
              </div>
            </>
          )}
        </div>
      )}
    </div>
  );
}
