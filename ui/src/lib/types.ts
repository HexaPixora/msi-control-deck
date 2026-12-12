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

/** Reply to "fan-curve". The speeds are percent, one for each temperature. */
export interface FanCurveStatus {
  available: boolean;
  error: string | null;
  temperatures: number[];
  factory: number[];
  maxSpeed: number;
  /** The speeds in the controller now. */
  live: number[] | null;
  /** The controller follows its speeds instead of its automatic control. */
  on: boolean;
  /** The curve Control Deck keeps on; null while the fan is on automatic. */
  saved: number[] | null;
  /** Whose speeds the controller holds. */
  table: "factory" | "control-deck" | "unknown" | null;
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

/** A listed game as found on this laptop; title, path and icon are null when it was not found. */
export interface GameInfo {
  exe: string;
  title: string | null;
  path: string | null;
  icon: string | null;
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

/** How a drive, a volume or one finding is judged. */
export type DriveVerdict = "Good" | "Warn" | "Bad";

export interface DriveWarning {
  level: DriveVerdict;
  /** Plain words, ready to show. */
  text: string;
}

export interface VolumeReport {
  /** "C:". */
  letter: string;
  label: string | null;
  sizeBytes: number;
  freeBytes: number;
  freePercent: number;
  verdict: DriveVerdict;
}

/** One internal drive. Null: the drive or Windows does not report it. */
export interface DriveReport {
  model: string;
  sizeBytes: number;
  bus: string;
  kind: string;
  /** Windows' own verdict: "Healthy", "Warning", "Unhealthy" or "Unknown". */
  health: string;
  firmwareVersion: string | null;
  isSystem: boolean;
  temperatureC: number | null;
  /** From here on the drive is judged hot. */
  temperatureLimitC: number;
  /** Share of the rated life used; can pass 100. */
  wearPercent: number | null;
  powerOnHours: number | null;
  /** From Windows' counters (Administrator only): uncorrected read and write errors. */
  readErrors: number | null;
  writeErrors: number | null;
  volumes: VolumeReport[];
  /** Worst first. */
  warnings: DriveWarning[];
  verdict: DriveVerdict;
  /** Why some figures are missing. */
  note: string | null;
}

export interface MemoryModule {
  slot: string | null;
  sizeBytes: number;
  maker: string | null;
  partNumber: string | null;
  speedMts: number | null;
  ratedMts: number | null;
}

export interface GpuInfo {
  name: string;
  driverVersion: string | null;
  /** The maker's own number, such as NVIDIA's "560.94", when it differs from Windows'. */
  vendorVersion: string | null;
  driverDate: string | null;
  memoryBytes: number | null;
}

/** What the laptop is. Null: Windows does not report it. */
export interface AboutReport {
  manufacturer: string | null;
  model: string | null;
  board: string | null;
  sku: string | null;
  biosVersion: string | null;
  /** yyyy-MM-dd. */
  biosDate: string | null;
  biosVendor: string | null;
  /** The embedded controller's firmware, read through the firmware interface. */
  controllerVersion: string | null;
  cpu: { name: string; cores: number; threads: number } | null;
  memory: { totalBytes: number; slotsUsed: number; slotsTotal: number | null; speedMts: number | null; ratedMts: number | null; modules: MemoryModule[] } | null;
  gpus: GpuInfo[];
  windows: { edition: string; release: string | null; build: string; architecture: string | null } | null;
  batteryDesignWh: number | null;
  batteryFullWh: number | null;
  agentVersion: string;
  /** Shown only behind "Show serial numbers". */
  serials: { system: string | null; board: string | null };
}

export interface DeviceInfoReport {
  drives: DriveReport[];
  drivesError: string | null;
  about: AboutReport | null;
  aboutError: string | null;
  readAt: string;
}

/** A screen in use, as the tray app reads it. */
export interface DisplayInfo {
  name: string;
  builtIn: boolean;
  width: number;
  height: number;
  refreshHz: number;
}

/** Reply to "device-info": the agent's report plus what only the tray app can see. */
export interface DeviceInfoReply {
  device: DeviceInfoReport | null;
  deviceError: string | null;
  displays: DisplayInfo[];
  trayVersion: string | null;
}

/** The pages in the sidebar. */
export type View = "home" | "performance" | "battery" | "games" | "apps" | "settings";
