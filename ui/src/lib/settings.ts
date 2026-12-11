import { request } from "./bridge";
import type { Profile } from "./profiles";

/**
 * Game Mode: what happens when a listed game starts. Read by the tray app, which watches for the games.
 * The games are the lag detective's list (lag-status / lag-games-set), so there is one list.
 */
export interface GameModeSettings {
  enabled: boolean;
  /** A built-in or custom profile id; an unknown id means Performance. */
  profileId: string;
  /** Cooler Boost on as soon as the game starts, instead of waiting for the temperature rule. */
  boostAtStart: boolean;
  /** Windows graphics preference "High performance" (the RTX GPU) for each listed game. */
  preferDiscreteGpu: boolean;
  /** Game prep: "wsl --shutdown", which also stops Docker's engine. */
  shutDownWsl: boolean;
  /** Game prep: Free RAM after the other steps. */
  freeMemory: boolean;
  /** Game prep: apps to close, by app key (their executable path). */
  closeApps: { key: string; name: string }[];
}

export const defaultGameMode: GameModeSettings = {
  enabled: false,
  profileId: "performance",
  boostAtStart: true,
  preferDiscreteGpu: true,
  shutDownWsl: false,
  freeMemory: false,
  closeApps: [],
};

/**
 * Power source: the profile to apply when the laptop is plugged in or unplugged. Read by the tray app.
 * "same" (Keep the same on both) never changes anything; it is the default.
 */
export interface PowerSourceSettings {
  mode: "same" | "switch";
  /** A built-in or custom profile id; an unknown id means Performance. */
  pluggedIn: string;
  /** A built-in or custom profile id; an unknown id means Quiet. */
  battery: string;
}

export const defaultPowerSource: PowerSourceSettings = { mode: "same", pluggedIn: "performance", battery: "quiet" };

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
  gameMode: GameModeSettings;
  powerSource: PowerSourceSettings;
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
  gameMode: defaultGameMode,
  powerSource: defaultPowerSource,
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
    settings.gameMode = { ...defaultGameMode, ...(settings.gameMode ?? {}) };
    if (!Array.isArray(settings.gameMode.closeApps)) settings.gameMode.closeApps = [];
    settings.powerSource = { ...defaultPowerSource, ...(settings.powerSource ?? {}) };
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
