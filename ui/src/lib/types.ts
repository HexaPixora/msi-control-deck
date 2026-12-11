export interface FirmwareState {
  interfaceMajor: number;
  interfaceMinor: number;
  controllerVersion: string;
  cpuTemperatureC: number;
  gpuTemperatureC: number;
  fanRpm: number;
  performanceMode: "Unknown" | "LowPower" | "Middle" | "Highest";
  fanMode: "Unknown" | "Auto" | "Silent" | "Advanced";
  coolerBoost: boolean;
  superBattery: boolean;
  chargeLimitPercent: number | null;
  isVerifiedController: boolean;
}

export interface AutoBoostSettings {
  enabled: boolean;
  onAtC: number;
  offBelowC: number;
}

export interface AutoBoostStatus {
  settings: AutoBoostSettings;
  /** Cooler Boost is on because the rule turned it on. */
  active: boolean;
  /** The user switched it off by hand; the rule waits until the laptop is cool. */
  paused: boolean;
}

/** The Windows CPU cap and how fast the CPU runs now. */
export interface CpuStatus {
  maxStateAcPercent: number | null;
  maxStateDcPercent: number | null;
  speedMhz: number | null;
  baseMhz: number | null;
  /** Below 100: heat, power or the cap is holding the CPU back. */
  limitPercent: number | null;
  error: string | null;
  /** The offered choice the plan matches ("100", "99", "80", "60", "4200", "3800", "3400"), or null when none. Missing from older agents. */
  choice?: string | null;
  /** "Maximum processor frequency" of the P-cores in MHz; 0 is no cap. */
  clockCapAcMhz?: number | null;
  clockCapDcMhz?: number | null;
}

/** Battery health and power, read-only from Windows. Null: Windows does not report it. */
export interface BatteryReport {
  present: boolean;
  chemistry: string | null;
  designCapacityWh: number | null;
  fullChargeCapacityWh: number | null;
  remainingWh: number | null;
  /** Design capacity lost, 0 to 100. */
  wearPercent: number | null;
  cycleCount: number | null;
  pluggedIn: boolean;
  charging: boolean;
  discharging: boolean;
  /** Positive while charging, negative while discharging. */
  rateWatts: number | null;
  /** To the charge limit when one is set. */
  minutesToFull: number | null;
  minutesToEmpty: number | null;
  error: string | null;
}

export interface StatusReport {
  autoBoost?: AutoBoostStatus | null;
  battery?: BatteryReport | null;
  cpu?: CpuStatus | null;
  firmware: { available: boolean; error: string | null; state: FirmwareState | null; readAt: string | null };
  memory: {
    totalBytes: number;
    availableBytes: number;
    usedBytes: number;
    commitUsedBytes: number;
    commitLimitBytes: number;
    systemCacheBytes: number;
  };
  processCount: number;
  agentVersion: string;
  elevated: boolean;
}

export interface AppInfo {
  key: string;
  name: string;
  publisher: string | null;
  exePath: string | null;
  processCount: number;
  privateBytes: number;
  workingSetBytes: number;
  isProtected: boolean;
  pids: number[];
  services: string[];
}

export interface ServiceInfo {
  name: string;
  displayName: string;
  startMode: string;
  processId: number;
  exePath: string | null;
  description: string | null;
  isProtected: boolean;
}

export interface FirmwareWriteResult {
  applied: boolean;
  message: string;
}

export interface FreeMemoryResult {
  freed: boolean;
  message: string;
  freedBytes: number;
  failures: string[];
}

export interface StopResult {
  stopped: boolean;
  message: string;
  processesEnded?: number;
  servicesStopped?: string[];
  failures?: string[];
  /** The app ignored the polite close; the user may choose to force it. */
  needsForce?: boolean;
}

/** Game Mode as the tray app sees it. */
/** The tray app's Fn key listener (host command "fn-keys-status"). */
export interface FnKeyStatus {
  listening: boolean;
  error: string | null;
  /** MSI's broker (microphone key, popups) is running. */
  msiBroker: boolean;
  /** MSI Center's service (mode key) is running. */
  msiCenter: boolean;
  lastKey: string | null;
  lastKeyAt: string | null;
  lightsProblem: string | null;
}

/** Agent command "fn-keys": the keyboard registers, read only. */
export interface FnKeyRegisters {
  available: boolean;
  error: string | null;
  fnLock: boolean | null;
  msiFlag: boolean | null;
  micLight: boolean | null;
  speakerLight: boolean | null;
  keyFlagsRaw: number | null;
  micLightRaw: number | null;
  speakerLightRaw: number | null;
}

export interface GameModeStatus {
  enabled: boolean;
  active: boolean;
  game: string | null;
  gamePath: string | null;
  since: string | null;
  /** What happened at the last start or end, for example a step that did not take. */
  notes: string[];
  /** Goes up with each start and end, so the panel shows `message` once. */
  seq: number;
  message: string | null;
  /** Something did not take; shown as a warning. */
  warn: boolean;
}

/** One reading for the live graphs (agent `history`). Null: not read at that moment. */
export interface HistorySample {
  at: string;
  cpuTemperatureC: number | null;
  gpuTemperatureC: number | null;
  cpuSpeedGhz: number | null;
  fanRpm: number | null;
  /** From nvidia-smi, read only while the graphs are on screen. */
  gpuPowerW: number | null;
  cpuLoadPercent: number | null;
  gpuLoadPercent: number | null;
}

export interface HistoryReport {
  intervalSeconds: number;
  /** How many samples the agent keeps: capacity × interval is the window. */
  capacity: number;
  /** Oldest first, at most about 150. */
  samples: HistorySample[];
  gpuError: string | null;
}
