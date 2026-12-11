import { Layers } from "lucide-react";
import { useCallback, useEffect, useState } from "react";
import { Button, Section } from "@/components/ui";
import { request } from "@/lib/bridge";
import { cn } from "@/lib/utils";

export interface GpuSwitchInfo {
  available: boolean;
  error: string | null;
  switchSupported: boolean;
  integratedSupported: boolean;
  discreteSupported: boolean;
  /** 0 = MSHybrid, 1 = Discrete, 2 = Integrated (numbers from MSI's own software). */
  currentMode: number;
  requestedMode: number;
}

interface GpuSwitchResult {
  applied: boolean;
  shutdownNeeded: boolean;
  message: string;
}

const modes = [
  { id: 0, arg: "hybrid", name: "MSHybrid", hint: "Switches between Intel and NVIDIA graphics automatically." },
  { id: 2, arg: "integrated", name: "Integrated", hint: "Intel graphics only. NVIDIA is off, for longer battery life." },
] as const;

export const gpuModeName = (id: number) => (id === 1 ? "Discrete" : (modes.find((m) => m.id === id)?.name ?? `Mode ${id}`));
const modeName = gpuModeName;

/** The BIOS graphics setting, read when shown. Info is null until the answer comes, or when it fails. */
export function useGpuSwitch() {
  const [info, setInfo] = useState<GpuSwitchInfo | null>(null);
  const load = useCallback(() => request<GpuSwitchInfo>("gpu-switch").then(setInfo, () => setInfo(null)), []);
  useEffect(() => void load(), [load]);
  return { info, load };
}

export function GraphicsSection() {
  const { info, load } = useGpuSwitch();
  const [asking, setAsking] = useState<(typeof modes)[number] | null>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<GpuSwitchResult | null>(null);

  const apply = async (mode: (typeof modes)[number]) => {
    setAsking(null);
    setBusy(true);
    setResult(null);
    try {
      setResult(await request<GpuSwitchResult>("gpu-switch-set", mode.arg, 40000));
    } catch (e) {
      setResult({ applied: false, shutdownNeeded: false, message: e instanceof Error ? e.message : String(e) });
    } finally {
      setBusy(false);
      void load();
    }
  };

  const usable = info?.available && info.switchSupported;
  const pending = usable && info.requestedMode !== info.currentMode;

  return (
    <Section
      flush
      icon={<Layers />}
      title="Graphics"
      aside={usable ? pending ? <span className="text-warn">{modeName(info.requestedMode)} after next shutdown</span> : `${modeName(info.currentMode)} active` : undefined}
    >
      <div className="border-t">
        {!usable && (
          <div className="text-muted-foreground px-3 py-2.5">
            {info?.error ?? (info ? "The BIOS reports that the graphics switch is not supported." : "Graphics mode is not available.")}
          </div>
        )}
        {usable && (
          <>
            <div role="radiogroup" aria-label="Graphics mode">
              {modes
                .filter((mode) => mode.id !== 2 || info.integratedSupported)
                .map((mode) => {
                  const active = info.currentMode === mode.id;
                  return (
                    <button
                      key={mode.id}
                      role="radio"
                      aria-checked={active}
                      disabled={busy}
                      onClick={() => {
                        setResult(null);
                        if (active && !pending) return;
                        setAsking(mode);
                      }}
                      className="focus-inset hover:bg-accent/50 flex w-full items-center gap-3 border-b px-3 py-2.5 text-left disabled:opacity-60"
                    >
                      <span className={cn("flex size-3.5 shrink-0 items-center justify-center rounded-full border", active && "border-primary")}>
                        {active && <span className="bg-primary size-2 rounded-full" />}
                      </span>
                      <span className="min-w-0 flex-1">
                        <span className="font-medium">{mode.name}</span>
                        {active && <span className="text-muted-foreground ml-2 text-[11px]">Active</span>}
                        {pending && info.requestedMode === mode.id && <span className="text-warn ml-2 text-[11px]">After next shutdown</span>}
                        <span className="text-muted-foreground mt-0.5 block text-[11px]">{mode.hint}</span>
                      </span>
                    </button>
                  );
                })}
            </div>

            {asking && (
              <div className="space-y-2 border-b px-3 py-2.5" role="alertdialog" aria-label="Confirm graphics switch">
                <div className="font-medium">
                  {asking.id === info.currentMode ? `Stay on ${asking.name}?` : `Switch to ${asking.name}?`}
                </div>
                <ul className="text-muted-foreground list-disc space-y-0.5 pl-4 text-[11px]">
                  {asking.id === info.currentMode ? (
                    <li>Withdraws the switch that is waiting for the next shutdown. Changes the BIOS graphics setting.</li>
                  ) : (
                    <>
                      <li>Changes the BIOS graphics setting and two firmware values.</li>
                      <li>Takes effect after a full shutdown. The laptop turns itself back on.</li>
                      <li>If drive C: uses BitLocker, have the recovery key at hand.</li>
                    </>
                  )}
                </ul>
                <div className="flex gap-2">
                  <Button variant="outline" className="h-7 px-2.5" onClick={() => void apply(asking)}>
                    {asking.id === info.currentMode ? "Withdraw" : "Switch"}
                  </Button>
                  <Button variant="outline" className="h-7 px-2.5" onClick={() => setAsking(null)}>
                    Cancel
                  </Button>
                </div>
              </div>
            )}

            {busy && <div className="text-muted-foreground border-b px-3 py-2.5 text-[11px]">Writing and checking each step. This takes about 10 seconds.</div>}

            {result && (
              <div className="space-y-2 border-b px-3 py-2.5">
                <div className={cn("text-[11px]", result.applied ? "text-foreground" : "text-warn")}>{result.message}</div>
                {result.shutdownNeeded && (
                  <Button variant="outline" className="h-7 px-2.5" onClick={() => void request("shut-down")}>
                    Shut down now
                  </Button>
                )}
              </div>
            )}

            <div className="text-muted-foreground px-3 py-2 text-[11px]">
              Read from the BIOS: {modeName(info.currentMode)} active. Discrete only: {info.discreteSupported ? "supported, not offered" : "not supported by this BIOS"}.
            </div>
          </>
        )}
      </div>
    </Section>
  );
}
