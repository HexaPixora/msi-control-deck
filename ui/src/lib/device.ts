import { useCallback, useEffect, useState } from "react";
import { request } from "./bridge";
import type { DeviceInfoReply, DisplayInfo } from "./types";
import { formatBytes } from "./utils";

// Drive health and the laptop's details. The agent keeps drive readings for a
// minute and the details for ten, and the panel shares one copy between Home
// and Settings, so asking often costs little.

const keepFor = 30_000;
let cached: { reply: DeviceInfoReply; at: number } | null = null;
let inFlight: Promise<DeviceInfoReply> | null = null;

function load(force: boolean): Promise<DeviceInfoReply> {
  if (!force && cached && Date.now() - cached.at < keepFor) return Promise.resolve(cached.reply);
  inFlight ??= request<DeviceInfoReply>("device-info", undefined, 40_000)
    .then((reply) => {
      cached = { reply, at: Date.now() };
      return reply;
    })
    .finally(() => {
      inFlight = null;
    });
  return inFlight;
}

/** The device report, read on mount and then every `everyMs` while the caller is shown. */
export function useDeviceInfo(everyMs = 60_000) {
  const [reply, setReply] = useState<DeviceInfoReply | null>(cached?.reply ?? null);
  const [error, setError] = useState<string | null>(null);

  const refresh = useCallback(async (force = false) => {
    try {
      setReply(await load(force));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, []);

  useEffect(() => {
    void refresh();
    const timer = setInterval(() => void refresh(), everyMs);
    return () => clearInterval(timer);
  }, [refresh, everyMs]);

  return { reply, error, refresh };
}

/** Drive sizes the way makers print them: 512 GB, 1 TB (powers of ten). */
export function formatDriveSize(bytes: number): string {
  const tb = bytes / 1e12;
  if (tb >= 1) return `${tb >= 10 ? tb.toFixed(0) : tb.toFixed(tb % 1 < 0.05 ? 0 : 1)} TB`;
  return `${Math.round(bytes / 1e9)} GB`;
}

/** "1.3 years", "40 days", "9 h". */
export function formatHours(hours: number): string {
  if (hours >= 24 * 365) return `${(hours / (24 * 365)).toFixed(1)} years`;
  if (hours >= 48) return `${Math.round(hours / 24)} days`;
  return `${hours} h`;
}

export function displayText(d: DisplayInfo): string {
  const size = d.width && d.height ? `${d.width} × ${d.height}` : "Size unknown";
  return d.refreshHz ? `${size} at ${Math.round(d.refreshHz)} Hz` : size;
}

/** Plain text for a support request. Serial numbers only when the user chose to show them. */
export function detailsText(reply: DeviceInfoReply, withSerials: boolean): string {
  const lines: string[] = [];
  const add = (label: string, value: string | null | undefined) => value && lines.push(`${label}: ${value}`);
  const a = reply.device?.about;

  if (a) {
    add("Laptop", [a.manufacturer, a.model].filter(Boolean).join(" ") || null);
    add("Board", [a.board, a.sku && `SKU ${a.sku}`].filter(Boolean).join(", ") || null);
    add("BIOS", [a.biosVersion, a.biosDate].filter(Boolean).join(", ") || null);
    add("EC firmware", a.controllerVersion);
    if (a.cpu) add("CPU", `${a.cpu.name} (${a.cpu.cores} cores, ${a.cpu.threads} threads)`);
    if (a.memory) add("Memory", memoryText(a.memory));
    for (const m of a.memory?.modules ?? []) add(`  ${m.slot ?? "Module"}`, [formatBytes(m.sizeBytes), m.maker, m.partNumber].filter(Boolean).join(", "));
    for (const g of a.gpus) add("Graphics", `${g.name}, driver ${g.vendorVersion ? `${g.vendorVersion} (${g.driverVersion})` : g.driverVersion ?? "unknown"}${g.driverDate ? ` from ${g.driverDate}` : ""}`);
  }

  for (const d of reply.displays) add("Display", `${d.name}, ${displayText(d)}`);

  if (a?.windows) add("Windows", `${a.windows.edition}${a.windows.release ? ` ${a.windows.release}` : ""}, build ${a.windows.build}`);
  if (a?.batteryDesignWh) add("Battery", `${a.batteryDesignWh.toFixed(1)} Wh design${a.batteryFullWh ? `, holds ${a.batteryFullWh.toFixed(1)} Wh` : ""}`);

  for (const d of reply.device?.drives ?? []) {
    const figures = [
      d.health,
      d.temperatureC != null && `${d.temperatureC} °C`,
      d.wearPercent != null && `${d.wearPercent}% worn`,
      d.powerOnHours != null && `${d.powerOnHours.toLocaleString()} h on`,
    ].filter(Boolean);
    add("Drive", `${d.model}, ${formatDriveSize(d.sizeBytes)} ${d.bus} ${d.kind}: ${figures.join(", ")}`);
    for (const v of d.volumes) lines.push(`  ${v.letter} ${formatBytes(v.freeBytes)} free of ${formatBytes(v.sizeBytes)}`);
  }

  add("Control Deck", `panel ${reply.trayVersion ?? "unknown"}, service ${a?.agentVersion ?? "offline"}`);
  if (withSerials && a) {
    add("Serial number", a.serials.system);
    add("Board serial", a.serials.board);
  }
  return lines.join("\n");
}

export function memoryText(m: NonNullable<NonNullable<DeviceInfoReply["device"]>["about"]>["memory"]): string {
  if (!m) return "";
  const slots = m.slotsTotal ? `${m.slotsUsed} of ${m.slotsTotal} slots` : `${m.slotsUsed} ${m.slotsUsed === 1 ? "module" : "modules"}`;
  const speed = m.speedMts ? `, ${m.speedMts} MT/s${m.ratedMts && m.ratedMts > m.speedMts ? ` (rated ${m.ratedMts})` : ""}` : "";
  return `${formatBytes(m.totalBytes)}, ${slots}${speed}`;
}

/** Copies text; falls back to a hidden text box where the clipboard API is refused. */
export async function copyText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const box = document.createElement("textarea");
    box.value = text;
    box.style.position = "fixed";
    box.style.opacity = "0";
    document.body.appendChild(box);
    box.select();
    const done = document.execCommand("copy");
    box.remove();
    return done;
  }
}
