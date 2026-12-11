import { useState } from "react";
import { ClipboardCopy } from "lucide-react";
import { Button, Switch } from "@/components/ui";
import { copyText, detailsText, displayText, memoryText, useDeviceInfo } from "@/lib/device";
import { useNotify } from "@/lib/notify";
import type { StatusReport } from "@/lib/types";
import { formatBytes } from "@/lib/utils";

function Line({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="flex gap-3 border-b px-3 py-2 last:border-b-0">
      <div className="text-muted-foreground w-[84px] shrink-0 pt-px text-[11px]">{label}</div>
      <div className="min-w-0 flex-1 text-[12px] break-words select-text">{children}</div>
    </div>
  );
}

const Sub = ({ children }: { children: React.ReactNode }) => <div className="text-muted-foreground text-[11px]">{children}</div>;

/** One line for the folded group: the model and the service version. */
export function useAboutSummary(status: StatusReport | null): string {
  const { reply } = useDeviceInfo(10 * 60_000);
  const model = reply?.device?.about?.model;
  const service = `service ${status?.agentVersion ?? "offline"}`;
  return model ? `${model} · ${service}` : `Background ${service}`;
}

/**
 * The laptop's details, in place of MSI Center's My Device and System Info.
 * Serial numbers stay hidden, and out of the copied text, until the user shows them.
 */
export function AboutBody({ status }: { status: StatusReport | null }) {
  const { reply, error } = useDeviceInfo(10 * 60_000);
  const [serials, setSerials] = useState(false);
  const notify = useNotify();
  const a = reply?.device?.about;
  const firmware = status?.firmware.state;
  const ec = a?.controllerVersion ?? firmware?.controllerVersion;
  const problem = error ?? reply?.deviceError ?? reply?.device?.aboutError;

  const copy = async () => {
    if (!reply) return;
    const done = await copyText(detailsText(reply, serials));
    notify(done ? (serials ? "Details copied, with serial numbers." : "Details copied, without serial numbers.") : "The details could not be copied.", done ? "ok" : "warn");
  };

  return (
    <>
      {problem && !a && (
        <div className="text-muted-foreground border-b px-3 py-2 text-[11px]">
          {problem.includes("unknown command") ? "The laptop's details need the newer background service." : `The laptop's details are unavailable: ${problem}`}
        </div>
      )}
      {!reply && !problem && <div className="text-muted-foreground border-b px-3 py-2 text-[11px]">Reading the laptop's details…</div>}

      {a && (
        <>
          <Line label="Laptop">
            <div className="font-medium">{a.model ?? "Unknown model"}</div>
            <Sub>{[a.manufacturer, a.board && `board ${a.board}`, a.sku && `SKU ${a.sku}`].filter(Boolean).join(" · ")}</Sub>
          </Line>
          <Line label="BIOS">
            <div className="tabular-nums">{a.biosVersion ?? "Not reported"}</div>
            {(a.biosDate || a.biosVendor) && <Sub>{[a.biosDate, a.biosVendor].filter(Boolean).join(" · ")}</Sub>}
          </Line>
        </>
      )}
      <Line label="EC firmware">
        {ec ? (
          <>
            {ec}
            {firmware && !firmware.isVerifiedController && <span className="text-warn"> (unverified)</span>}
          </>
        ) : (
          <span className="text-muted-foreground">Not available</span>
        )}
      </Line>
      {a?.cpu && (
        <Line label="Processor">
          <div>{a.cpu.name}</div>
          <Sub>
            {a.cpu.cores} cores, {a.cpu.threads} threads
          </Sub>
        </Line>
      )}
      {a?.memory && (
        <Line label="Memory">
          <div>{memoryText(a.memory)}</div>
          {a.memory.modules.map((m, i) => (
            <Sub key={i}>
              {[m.slot, formatBytes(m.sizeBytes), m.maker, m.partNumber].filter(Boolean).join(" · ")}
            </Sub>
          ))}
        </Line>
      )}
      {a?.gpus.map((g) => (
        <Line key={g.name} label="Graphics">
          <div>{g.name}</div>
          <Sub>
            Driver {g.vendorVersion ? `${g.vendorVersion} (${g.driverVersion})` : (g.driverVersion ?? "unknown")}
            {g.driverDate && ` · ${g.driverDate}`}
            {g.memoryBytes && ` · ${formatBytes(g.memoryBytes)}`}
          </Sub>
        </Line>
      ))}
      {reply?.displays.map((d, i) => (
        <Line key={i} label="Display">
          <div className="tabular-nums">{displayText(d)}</div>
          <Sub>{d.name}</Sub>
        </Line>
      ))}
      {a?.windows && (
        <Line label="Windows">
          <div>
            {a.windows.edition}
            {a.windows.release && ` ${a.windows.release}`}
          </div>
          <Sub>
            Build {a.windows.build}
            {a.windows.architecture && ` · ${a.windows.architecture}`}
          </Sub>
        </Line>
      )}
      {a?.batteryDesignWh != null && (
        <Line label="Battery">
          <div className="tabular-nums">{a.batteryDesignWh.toFixed(1)} Wh design</div>
          {a.batteryFullWh != null && <Sub>Holds {a.batteryFullWh.toFixed(1)} Wh now</Sub>}
        </Line>
      )}
      <Line label="Control Deck">
        <div className="tabular-nums">Panel {reply?.trayVersion ?? "…"}</div>
        <Sub>Background service {status?.agentVersion ?? "offline"}</Sub>
      </Line>

      {a && (
        <div className="flex items-center gap-3 border-b px-3 py-2.5">
          <div className="min-w-0 flex-1">
            <div className="font-medium">Show serial numbers</div>
            <div className="text-muted-foreground mt-0.5 text-[11px]">Hidden by default. When shown, Copy details includes them.</div>
          </div>
          <Switch label="Show serial numbers" checked={serials} onChange={setSerials} />
        </div>
      )}
      {a && serials && (
        <>
          <Line label="Serial number">{a.serials.system ?? <span className="text-muted-foreground">Not reported</span>}</Line>
          <Line label="Board serial">{a.serials.board ?? <span className="text-muted-foreground">Not reported</span>}</Line>
        </>
      )}

      <div className="flex justify-end px-3 py-2.5">
        <Button variant="outline" className="h-7 text-[11px]" disabled={!reply} onClick={() => void copy()} title="Copies the laptop's details as text, for a support request.">
          <ClipboardCopy className="size-3" />
          Copy details
        </Button>
      </div>
    </>
  );
}
