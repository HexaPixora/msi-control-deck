// Shapes of the agent's lag recorder and cooling check (see LagModels.cs and CoolingCheck.cs).

export interface LagFinding {
  /** cpu-heat, cpu-limit, gpu-heat, gpu-power, memory, disk-reads or background */
  cause: string;
  severity: "high" | "medium" | "low";
  share: number;
  message: string;
  tip: string;
}

export interface LagReport {
  game: string | null;
  startedAt: string;
  endedAt: string;
  totalSeconds: number;
  sampleCount: number;
  trimmed: boolean;
  cpu: {
    throttledShare: number;
    hotShare: number;
    limitedShare: number;
    averageTemperatureC: number | null;
    maxTemperatureC: number | null;
    averageSpeedMhz: number | null;
    lowestLimitPercent: number | null;
    available: boolean;
  };
  gpu: {
    cappedShare: number;
    powerCapShare: number;
    thermalShare: number;
    averageTemperatureC: number | null;
    maxTemperatureC: number | null;
    averagePowerW: number | null;
    averageClockMhz: number | null;
    averageUtilizationPercent: number | null;
    available: boolean;
  };
  memory: {
    pressureShare: number;
    averageUsedShare: number;
    peakUsedShare: number;
    averageHardFaultsPerSecond: number | null;
    peakHardFaultsPerSecond: number | null;
    totalBytes: number;
    /** Heavy reading from the drive while memory was not full; missing in reports from before 1.1.2. */
    heavyReadShare?: number;
  };
  worstMinutes: { minute: number; startsAt: string; problemShare: number; mainCause: string; cpuTemperatureC: number | null; gpuTemperatureC: number | null }[];
  topBackground: { name: string; averageCpuPercent: number }[];
  findings: LagFinding[];
  /** Missing in reports from before 1.1.2. */
  fan?: { maxRpm: number | null; fullShareWhileHot: number | null } | null;
}

export interface LagStatus {
  recording: boolean;
  mode: "manual" | "auto" | null;
  game: string | null;
  startedAt: string | null;
  sampleCount: number;
  games: string[];
  current: LagReport | null;
  lastReport: LagReport | null;
  gpuError: string | null;
}

export interface CoolingCheckResult {
  verdict: "Healthy" | "NeedsService" | "Busy" | "FanFast" | "Unknown";
  message: string;
  tip: string | null;
  cpuTemperatureC: number | null;
  gpuTemperatureC: number | null;
  cpuBusyPercent: number | null;
  gpuUtilizationPercent: number | null;
  cpuTooHot: boolean;
  gpuTooHot: boolean;
  fanRpm?: number | null;
}

export function percent(share: number): string {
  return `${Math.round(share * 100)}%`;
}

export function duration(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  if (h > 0) return `${h} h ${m} min`;
  if (m > 0) return `${m} min ${s.toString().padStart(2, "0")} s`;
  return `${s} s`;
}

/** Same rule as the agent's GameList: "Game.exe " becomes "game". */
export function normalizeGame(name: string): string {
  return name.trim().replace(/\.exe$/i, "").toLowerCase();
}

/** A running clock for short labels: "2:14", "1:02:14". */
export function clock(seconds: number): string {
  const total = Math.max(0, Math.floor(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = (total % 60).toString().padStart(2, "0");
  return h > 0 ? `${h}:${m.toString().padStart(2, "0")}:${s}` : `${m}:${s}`;
}

/** "2 causes found" or "no slowdown found", for the change message when a report is ready. */
export function reportOutcome(report: LagReport | null | undefined): string {
  if (!report) return "no readings";
  const n = report.findings.length;
  return n === 0 ? "no slowdown found" : `${n} ${n === 1 ? "cause" : "causes"} found`;
}
