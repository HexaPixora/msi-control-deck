import { useEffect, useState } from "react";
import { isHosted } from "./bridge";
import type { StatusReport } from "./types";

// Battery level and charging state from the Battery Status API, which WebView2 offers
// to the panel's https page. Read-only, no host call. Null when the browser has none.

interface BatteryManager extends EventTarget {
  charging: boolean;
  level: number;
  /** Seconds, or Infinity when unknown. */
  chargingTime: number;
  dischargingTime: number;
}

export interface BatteryState {
  percent: number;
  charging: boolean;
  /** Minutes to full or to empty, when Windows knows. */
  minutesToFull: number | null;
  minutesToEmpty: number | null;
}

const events = ["chargingchange", "levelchange", "chargingtimechange", "dischargingtimechange"] as const;

function minutes(seconds: number) {
  return Number.isFinite(seconds) && seconds > 0 ? Math.round(seconds / 60) : null;
}

// Outside the tray host the browser reports this computer's battery, or a desk machine's
// make-believe one, so the sample page shows fixed numbers like the rest of its sample data.
const sample: BatteryState = { percent: 86, charging: true, minutesToFull: 25, minutesToEmpty: null };

export function useBattery(): BatteryState | null {
  const [state, setState] = useState<BatteryState | null>(isHosted ? null : sample);

  useEffect(() => {
    if (!isHosted) return;
    const getBattery = (navigator as Navigator & { getBattery?: () => Promise<BatteryManager> }).getBattery;
    if (!getBattery) return;
    let battery: BatteryManager | null = null;
    let alive = true;
    const read = () => {
      if (!battery || !alive) return;
      setState({
        percent: Math.round(battery.level * 100),
        charging: battery.charging,
        minutesToFull: battery.charging ? minutes(battery.chargingTime) : null,
        minutesToEmpty: battery.charging ? null : minutes(battery.dischargingTime),
      });
    };
    getBattery
      .call(navigator)
      .then((b) => {
        battery = b;
        read();
        events.forEach((name) => b.addEventListener(name, read));
      })
      .catch(() => setState(null));
    return () => {
      alive = false;
      events.forEach((name) => battery?.removeEventListener(name, read));
    };
  }, []);

  return state;
}

export interface BatteryNow {
  percent: number;
  charging: boolean;
  pluggedIn: boolean;
}

/**
 * Level and charging state for the strip and the Battery tab. The agent's report comes first:
 * it knows a laptop held at the charge limit is plugged in but not charging, which the browser
 * reports as charging. The browser's figures fill in when the agent has none.
 */
export function batteryNow(status: StatusReport | null, browser: BatteryState | null): BatteryNow | null {
  const report = status?.battery;
  if (report?.present && report.remainingWh != null && report.fullChargeCapacityWh) {
    return {
      percent: Math.min(100, Math.round((report.remainingWh / report.fullChargeCapacityWh) * 100)),
      charging: report.charging,
      pluggedIn: report.pluggedIn,
    };
  }
  return browser ? { percent: browser.percent, charging: browser.charging, pluggedIn: browser.charging } : null;
}
