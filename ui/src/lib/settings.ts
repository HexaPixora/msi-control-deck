import { request } from "./bridge";
import type { Profile } from "./profiles";

export interface Settings {
  theme: "dark" | "light" | "system";
  /** Panel stays open when another window is clicked. */
  keepOpen: boolean;
  /** Ask before stopping an app or service. */
  confirmStop: boolean;
  /** Switching mode also sets the matching Windows power mode. */
  pairWindowsPowerMode: boolean;
  showSensors: boolean;
  showMemory: boolean;
  /** List Windows and security components (they can never be stopped). */
  showProtected: boolean;
  refresh: "normal" | "slow";
  /** The user's own profiles; the built-in ones are not stored. */
  profiles: Profile[];
}

export const defaultSettings: Settings = {
  theme: "dark",
  keepOpen: false,
  confirmStop: false,
  pairWindowsPowerMode: true,
  showSensors: true,
  showMemory: true,
  showProtected: true,
  refresh: "normal",
  profiles: [],
};

export interface SettingsReply {
  settings: Partial<Settings> | null;
  autostart: boolean;
}

export async function loadSettings(): Promise<{ settings: Settings; autostart: boolean }> {
  try {
    const reply = await request<SettingsReply>("get-settings");
    const settings = { ...defaultSettings, ...(reply.settings ?? {}) };
    if (!Array.isArray(settings.profiles)) settings.profiles = [];
    return { settings, autostart: reply.autostart };
  } catch {
    return { settings: defaultSettings, autostart: true };
  }
}

export function saveSettings(settings: Settings): Promise<unknown> {
  return request("set-settings", JSON.stringify(settings));
}

export function applyTheme(theme: Settings["theme"]) {
  const dark = theme === "dark" || (theme === "system" && window.matchMedia("(prefers-color-scheme: dark)").matches);
  document.documentElement.classList.toggle("dark", dark);
}

/** Polling intervals in milliseconds for status, apps and services. */
export function intervals(refresh: Settings["refresh"]) {
  return refresh === "slow" ? { status: 10000, apps: 15000, services: 30000 } : { status: 3000, apps: 5000, services: 15000 };
}
