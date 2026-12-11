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

export interface StatusReport {
  autoBoost?: AutoBoostStatus | null;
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
