import type { CoolingCheckResult, LagReport, LagStatus } from "./lag";
import type { GameInfo, AppInfo, FanCurveStatus, HistoryReport, HistorySample, ServiceInfo, StatusReport } from "./types";
import { deviceInfoSample } from "./device-mock";

// Sample data for running the UI in a browser without the tray host.

const GB = 1024 ** 3;
const MB = 1024 ** 2;

const status: StatusReport = {
  firmware: {
    available: true,
    error: null,
    readAt: new Date().toISOString(),
    state: {
      interfaceMajor: 2,
      interfaceMinor: 8,
      controllerVersion: "15K1IMS1.113",
      cpuTemperatureC: 71,
      gpuTemperatureC: 58,
      fanRpm: 3120,
      performanceMode: "Highest",
      fanMode: "Auto",
      coolerBoost: false,
      superBattery: false,
      chargeLimitPercent: 100,
      isVerifiedController: true,
    },
  },
  memory: {
    totalBytes: 15.7 * GB,
    availableBytes: 3.3 * GB,
    usedBytes: 12.4 * GB,
    commitUsedBytes: 22.4 * GB,
    commitLimitBytes: 31.4 * GB,
    systemCacheBytes: 1.6 * GB,
  },
  processCount: 328,
  agentVersion: "sample",
  elevated: true,
  autoBoost: { settings: { enabled: false, onAtC: 88, offBelowC: 75 }, active: false, paused: false },
  cpu: { maxStateAcPercent: 99, maxStateDcPercent: 99, speedMhz: 2294, baseMhz: 2400, limitPercent: 100, error: null, choice: "99", clockCapAcMhz: 0, clockCapDcMhz: 0 },
  battery: {
    present: true,
    chemistry: "LION",
    designCapacityWh: 52.0,
    fullChargeCapacityWh: 31.8,
    remainingWh: 27.4,
    wearPercent: 38.9,
    cycleCount: null,
    pluggedIn: false,
    charging: false,
    discharging: true,
    rateWatts: -14.2,
    minutesToFull: null,
    minutesToEmpty: 116,
    error: null,
  },
};

const app = (name: string, publisher: string, mb: number, procs: number, extra: Partial<AppInfo> = {}): AppInfo => ({
  key: name,
  name,
  publisher,
  exePath: `C:\\Program Files\\${name}\\${name}.exe`,
  processCount: procs,
  privateBytes: mb * MB,
  workingSetBytes: mb * MB * 0.6,
  isProtected: false,
  pids: Array.from({ length: procs }, (_, i) => 1000 + i),
  services: [],
  ...extra,
});

const apps: AppInfo[] = [
  app("Firefox", "Mozilla Corporation", 4721, 28),
  app("Visual Studio Code", "Microsoft Corporation", 2667, 21),
  app("Docker Desktop", "Docker Inc.", 516, 6, { services: ["com.docker.service"] }),
  app("Slack", "Slack Technologies", 685, 7),
  app("Antimalware Service Executable", "Microsoft Corporation", 492, 1, { isProtected: true, services: ["WinDefend"] }),
  app("Host Process for Windows Services", "Microsoft Corporation", 482, 82, { isProtected: true }),
  app("NVIDIA Container", "NVIDIA Corporation", 261, 7, { services: ["NVDisplay.ContainerLocalSystem", "NvContainerLocalSystem"] }),
  app("MSI Foundation Service", "Micro-Star International", 149, 1, { services: ["MSI Foundation Service"] }),
  app("Nahimic service", "Nahimic", 38, 1, { services: ["NahimicService"] }),
].sort((a, b) => b.privateBytes - a.privateBytes);

const services: ServiceInfo[] = [
  ["NahimicService", "Nahimic service", "Auto"],
  ["NVDisplay.ContainerLocalSystem", "NVIDIA Display Container LS", "Auto"],
  ["com.docker.service", "Docker Desktop Service", "Manual"],
  ["WinDefend", "Microsoft Defender Antivirus Service", "Auto"],
  ["Spooler", "Print Spooler", "Auto"],
  ["WSearch", "Windows Search", "Auto"],
].map(([name, displayName, startMode], i) => ({
  name,
  displayName,
  startMode,
  processId: 2000 + i,
  exePath: null,
  description: null,
  isProtected: i >= 3,
}));

// A 42-minute session shaped like this laptop's real readings: CPU at 95 °C,
// GPU capped by power and heat, memory nearly full with dev tools open.
const lagReport: LagReport = {
  game: "eldenring",
  startedAt: new Date(Date.now() - 3 * 3600_000).toISOString(),
  endedAt: new Date(Date.now() - 3 * 3600_000 + 42 * 60_000).toISOString(),
  totalSeconds: 42 * 60 + 17,
  sampleCount: 2537,
  trimmed: false,
  cpu: { throttledShare: 0.46, hotShare: 0.41, limitedShare: 0.12, averageTemperatureC: 92.4, maxTemperatureC: 96, averageSpeedMhz: 2210, lowestLimitPercent: 71, available: true },
  gpu: { cappedShare: 0.88, powerCapShare: 0.84, thermalShare: 0.33, averageTemperatureC: 79.1, maxTemperatureC: 84, averagePowerW: 43.6, averageClockMhz: 2205, averageUtilizationPercent: 91, available: true },
  memory: { pressureShare: 0.18, averageUsedShare: 0.83, peakUsedShare: 0.94, averageHardFaultsPerSecond: 412, peakHardFaultsPerSecond: 3920, totalBytes: 15.7 * GB, heavyReadShare: 0.08 },
  worstMinutes: [
    { minute: 31, startsAt: "", problemShare: 1, mainCause: "gpu", cpuTemperatureC: 95.5, gpuTemperatureC: 83.6 },
    { minute: 12, startsAt: "", problemShare: 0.97, mainCause: "cpu", cpuTemperatureC: 95.8, gpuTemperatureC: 80.2 },
    { minute: 2, startsAt: "", problemShare: 0.9, mainCause: "memory", cpuTemperatureC: 88, gpuTemperatureC: 74.5 },
  ],
  topBackground: [
    { name: "firefox", averageCpuPercent: 6.2 },
    { name: "vmmemWSL", averageCpuPercent: 4.8 },
    { name: "Code", averageCpuPercent: 2.1 },
    { name: "MsMpEng", averageCpuPercent: 1.4 },
  ],
  findings: [
    { cause: "gpu-power", severity: "high", share: 0.84, message: "The graphics card hit its power limit while busy for 84% of the session (about 44 W on average).", tip: "The power limit is fixed on this laptop. Keep the charger plugged in, lower graphics settings or cap the frame rate." },
    { cause: "cpu-heat", severity: "high", share: 0.41, message: "CPU was at 95 °C or more for 41% of the session, with the fan already at full speed.", tip: "The cooling cannot keep up, and no fan setting will change that. Have the fan and vents cleaned and the thermal paste replaced. Until then, cap the frame rate and lower the graphics settings." },
    { cause: "gpu-heat", severity: "high", share: 0.33, message: "The graphics card slowed itself down because of heat while busy for 33% of the session, with the fan already at full speed.", tip: "Same cause and same fix as the CPU heat: the two share one fan." },
    { cause: "memory", severity: "medium", share: 0.18, message: "Memory was nearly full for 18% of the session.", tip: "Close browsers, WSL or Docker and other heavy apps before playing, or use Free RAM." },
    { cause: "cpu-limit", severity: "medium", share: 0.12, message: "Windows held the CPU below full speed for 12% of the session.", tip: "Plug in the charger, choose the Highest performance mode while playing, and keep the CPU limit at 100%." },
    { cause: "background", severity: "medium", share: 0.062, message: "firefox used 6% of the CPU in the background.", tip: "Close firefox while playing, or stop it from the Apps list." },
    { cause: "disk-reads", severity: "low", share: 0.08, message: "Windows read a lot from the drive for 8% of the session while memory was not full.", tip: "This is usually the game loading its files. If it stutters when you enter new areas, lower the texture quality." },
  ],
  fan: { maxRpm: 7164, fullShareWhileHot: 0.93 },
};

// cs2 has a title and logo; the other games are not found, so they keep their file name and a letter.
function gameInfoSample(arg?: string): GameInfo[] {
  const svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect width="64" height="64" rx="12" fill="#b45309"/><circle cx="32" cy="32" r="16" fill="#fde68a"/></svg>';
  return (JSON.parse(arg ?? "[]") as string[]).map((exe) =>
    exe === "cs2" || exe === "game"
      ? { exe, title: exe === "cs2" ? "Sample Shooter 2" : "Sample Game", path: `C:\\Games\\Sample\\${exe}.exe`, icon: `data:image/svg+xml,${encodeURIComponent(svg)}` }
      : { exe, title: null, path: null, icon: null },
  );
}

const lag: LagStatus = { recording: false, mode: null, game: null, startedAt: null, sampleCount: 0, games: ["eldenring", "cs2"], current: null, lastReport: lagReport, gpuError: null };

function lagCommand(command: string, arg?: string): LagStatus {
  if (command === "lag-start" && !lag.recording) {
    Object.assign(lag, { recording: true, mode: "manual", game: null, startedAt: new Date().toISOString(), sampleCount: 0 });
    lag.current = { ...lagReport, game: null, totalSeconds: 0, findings: lagReport.findings.slice(0, 2), worstMinutes: [] };
  } else if (command === "lag-stop" && lag.recording) {
    const seconds = (Date.now() - new Date(lag.startedAt!).getTime()) / 1000;
    lag.lastReport = { ...lag.current!, startedAt: lag.startedAt!, totalSeconds: seconds };
    Object.assign(lag, { recording: false, mode: null, startedAt: null, current: null });
  } else if (command === "lag-games-set") {
    lag.games = JSON.parse(arg ?? "[]");
  } else if (command === "lag-status" && lag.recording && lag.current) {
    lag.current.totalSeconds = (Date.now() - new Date(lag.startedAt!).getTime()) / 1000;
  }
  return { ...lag };
}

const coolingCheck: CoolingCheckResult = {
  verdict: "NeedsService",
  message: "At light load, even with the fan at full speed, the CPU is at 84 °C (over 80 °C) and the graphics card is at 68 °C (over 65 °C). The cooling likely needs service.",
  tip: "Have the fans cleaned of dust and the thermal paste replaced. If that was done recently, have the heatsink's fit checked. Until then, use a cooling stand and keep the vents clear.",
  cpuTemperatureC: 84,
  gpuTemperatureC: 68,
  cpuBusyPercent: 9,
  gpuUtilizationPercent: 2,
  cpuTooHot: true,
  gpuTooHot: true,
  fanRpm: 7058,
};

const pageLoaded = Date.now();

// Open the dev page with ?fan=on, ?fan=lost, ?fan=unknown or ?fan=fail to see the fan curve's other states.
const fanCase = new URLSearchParams(location.search).get("fan");
const factorySpeeds = [38, 40, 45, 54, 60, 68];
const sampleCurve = [45, 50, 58, 68, 76, 85];
const fanCurve: FanCurveStatus = {
  available: true,
  error: null,
  temperatures: [0, 51, 58, 65, 73, 78],
  factory: factorySpeeds,
  maxSpeed: 100,
  live: fanCase === "on" ? sampleCurve : fanCase === "unknown" ? [50, 50, 60, 70, 80, 150] : factorySpeeds,
  on: fanCase === "on",
  saved: fanCase === "on" || fanCase === "lost" ? sampleCurve : null,
  table: fanCase === "on" ? "control-deck" : fanCase === "unknown" ? "unknown" : "factory",
};
if (fanCurve.on) status.firmware.state!.fanMode = "Advanced";

function setFanCurve(arg?: string) {
  if (arg !== "off" && fanCase === "fail")
    return { applied: false, message: "The fan curve was not turned on: the fan mode reads 0x0D, expected 0x8D. The fan is back on factory speeds and automatic control." };
  const speeds = arg === "off" ? null : (arg ?? "").split(",").map(Number);
  Object.assign(fanCurve, { live: speeds ?? factorySpeeds, on: !!speeds, saved: speeds, table: speeds ? "control-deck" : "factory" });
  status.firmware.state!.fanMode = speeds ? "Advanced" : "Auto";
  return { applied: true, message: speeds ? "The fan follows your curve." : "The fan is on factory speeds and automatic control." };
}

export function mockReply(command: string, _arg?: string): Promise<unknown> {
  const data: Record<string, unknown> = {
    status,
    apps,
    services,
    icon: null,
    // Sample behaviour: Slack ignores the polite close, everything else stops.
    "stop-app":
      _arg === "Slack"
        ? { stopped: false, needsForce: true, message: "Slack was asked to close but is still running. It may be waiting for you to save, or it keeps running in the background." }
        : { stopped: true, message: `${_arg} stopped.` },
    "force-stop-app": { stopped: true, message: `${_arg} stopped.` },
    "auto-boost-set": command !== "auto-boost-set" ? null : (() => {
      status.autoBoost!.settings = JSON.parse(_arg ?? "{}");
      return { applied: true, message: "Saved." };
    })(),
    "cooler-boost": command !== "cooler-boost" ? null : (() => {
      status.firmware.state!.coolerBoost = _arg === "on";
      return { applied: true, message: `Cooler Boost is ${_arg}.` };
    })(),
    "fan-curve": { ...fanCurve },
    "fan-curve-set": command !== "fan-curve-set" ? null : setFanCurve(_arg),
    "performance-mode": command !== "performance-mode" ? null : (() => {
      status.firmware.state!.performanceMode = _arg === "highest" ? "Highest" : _arg === "balanced" ? "Middle" : "LowPower";
      return { applied: true, message: "Performance mode changed." };
    })(),
    "get-settings": { settings: JSON.parse(localStorage.getItem("cd-settings") ?? "{}"), autostart: localStorage.getItem("cd-autostart") !== "off", version: "0.7.1" },
    "set-settings": command !== "set-settings" ? null : (localStorage.setItem("cd-settings", _arg ?? "{}"), true),
    autostart: command !== "autostart" ? null : (localStorage.setItem("cd-autostart", _arg ?? "on"), { applied: true, message: "" }),
    "charge-limit": command !== "charge-limit" ? null : (() => {
      status.firmware.state!.chargeLimitPercent = Number(_arg);
      return { applied: true, message: `The battery now stops charging at ${_arg}%.` };
    })(),
    "cpu-limit": command !== "cpu-limit" ? null : (() => {
      const cpu = status.cpu!;
      cpu.maxStateAcPercent = cpu.maxStateDcPercent = Number(_arg);
      cpu.speedMhz = _arg === "100" ? 3900 : Math.round(2400 * Math.min(1, Number(_arg) / 100) * 0.95);
      cpu.limitPercent = _arg === "100" ? 100 : Number(_arg);
      cpu.choice = _arg;
      cpu.clockCapAcMhz = cpu.clockCapDcMhz = 0;
      return { applied: true, message: _arg === "100" ? "Turbo Boost is on." : _arg === "99" ? "Turbo Boost is off." : `The CPU is capped at ${_arg}%.` };
    })(),
    "cpu-clock": command !== "cpu-clock" ? null : (() => {
      const cpu = status.cpu!;
      const mhz = Number(_arg);
      cpu.maxStateAcPercent = cpu.maxStateDcPercent = 100;
      cpu.clockCapAcMhz = cpu.clockCapDcMhz = mhz;
      cpu.choice = mhz === 0 ? "100" : _arg;
      cpu.speedMhz = mhz === 0 ? 3900 : Math.round(mhz * 0.97);
      cpu.limitPercent = 100;
      return { applied: true, message: mhz === 0 ? "Turbo Boost is on, with no clock cap." : `The CPU now stays at or below ${(mhz / 1000).toFixed(1)} GHz.` };
    })(),
    "gpu-switch": {
      available: true,
      error: null,
      switchSupported: true,
      integratedSupported: true,
      discreteSupported: false,
      currentMode: 0,
      requestedMode: Number(sessionStorage.getItem("cd-gpu") ?? 0),
    },
    "gpu-switch-set":
      command !== "gpu-switch-set"
        ? null
        : (sessionStorage.setItem("cd-gpu", _arg === "integrated" ? "2" : "0"),
          _arg === "integrated"
            ? { applied: true, shutdownNeeded: true, message: "Shut down to finish. The laptop turns itself back on in the new graphics mode." }
            : { applied: true, shutdownNeeded: false, message: "The pending graphics switch was withdrawn." }),
    "shut-down": true,
    "fn-keys-status": { listening: true, error: null, msiBroker: true, msiCenter: true, lastKey: "MicMute", lastKeyAt: new Date().toISOString(), lightsProblem: null },
    "fn-keys": { available: true, error: null, fnLock: false, msiFlag: true, micLight: false, speakerLight: false, keyFlagsRaw: 0x1f, micLightRaw: 0x48, speakerLightRaw: 0x00 },
    "fn-keys-sample": true,
    "mute-light": { applied: true, message: "The microphone light is on." },
    "update-check": { current: "0.7.1", latest: "0.8.0", available: true, notes: null, error: null },
    "update-install": { started: true, message: "Installing 0.8.0. Control Deck will reopen when it is done." },
    "free-memory": { freed: true, message: "Freed 2.1 GB.", freedBytes: 2.1 * GB, failures: [] },
    "stop-service": { stopped: true, message: `${_arg} stopped.` },
    "lag-status": command === "lag-status" ? lagCommand(command) : null,
    "lag-start": command === "lag-start" ? lagCommand(command) : null,
    "lag-stop": command === "lag-stop" ? lagCommand(command) : null,
    "lag-games-set": command === "lag-games-set" ? lagCommand(command, _arg) : null,
    "cooling-check": coolingCheck,
    // Open the dev page with ?game to see the Game Mode badge; its change message repeats every 15 s.
    "game-mode-status": {
      enabled: true,
      active: new URLSearchParams(location.search).has("game"),
      game: "Sample Game",
      gamePath: "C:\\Games\\Sample\\game.exe",
      since: new Date(pageLoaded).toISOString(),
      notes: ["WSL shut down", "2.1 GB freed"],
      seq: new URLSearchParams(location.search).has("game") ? 1 + Math.floor((Date.now() - pageLoaded) / 15000) : 0,
      message: "Game Mode on for Sample Game: Performance, Cooler Boost on, WSL shut down, 2.1 GB freed",
      warn: false,
    },
    history: command === "history" ? mockHistory() : null,
    // Open the dev page with ?unplug to see the power source change message; it repeats every 15 s.
    "power-source-status": {
      source: "battery",
      seq: new URLSearchParams(location.search).has("unplug") ? 1 + Math.floor((Date.now() - pageLoaded) / 15000) : 0,
      message: "Unplugged: Quiet applied",
      warn: false,
    },
    "pick-exe": { path: "C:\\Games\\Sample\\game.exe", name: "Sample Game" },
    "game-gpu-prefer": true,
    "game-added": true,
    "game-info": command === "game-info" ? gameInfoSample(_arg) : null,
    "device-info": command === "device-info" ? deviceInfoSample() : null,
    "screen-colour-status": { mode: sessionStorage.getItem("cd-screen") ?? "default", available: true, message: null },
    "screen-colour-set":
      command !== "screen-colour-set" ? null : (sessionStorage.setItem("cd-screen", _arg ?? "default"), { mode: _arg ?? "default", available: true, message: null }),
    "open-night-light": true,
  };
  // Open the dev page with ?slow to hold answers back and look at the loading states.
  const slow = new URLSearchParams(location.search).has("slow") ? 2500 : 0;
  return new Promise((resolve) =>
    setTimeout(() => resolve(data[command] ?? null), slow + (command === "cooling-check" || command === "fan-curve-set" ? 3000 : command.includes("stop") || command === "free-memory" ? 700 : 120)),
  );
}

/** Ten minutes of made-up readings that move with the clock: a hot idle CPU and a short game-like burst. */
function mockHistory(): HistoryReport {
  const interval = 2;
  const now = Date.now();
  const samples: HistorySample[] = [];
  // Open the dev page with ?fresh to see a history only a minute long, as after the agent starts.
  const count = new URLSearchParams(location.search).has("fresh") ? 30 : 300;
  for (let i = count - 1; i >= 0; i--) {
    const t = now - i * interval * 1000;
    const k = t / 1000;
    const burst = Math.max(0, Math.sin(k / 90)) ** 3;
    const wobble = Math.sin(k / 7) * 1.5 + Math.sin(k / 23) * 2;
    samples.push({
      at: new Date(t).toISOString(),
      cpuTemperatureC: Math.round(88 + burst * 7 + wobble),
      gpuTemperatureC: Math.round(66 + burst * 12 + wobble / 2),
      cpuSpeedGhz: Math.round((2.3 + burst * 1.5 + Math.sin(k / 5) * 0.25) * 100) / 100,
      fanRpm: Math.round((3100 + burst * 1900 + Math.sin(k / 31) * 120) / 10) * 10,
      gpuPowerW: i > 150 ? null : Math.round((12 + burst * 38 + Math.abs(wobble)) * 10) / 10,
      cpuLoadPercent: Math.round(Math.min(100, 14 + burst * 60 + Math.abs(Math.sin(k / 3)) * 18)),
      gpuLoadPercent: i > 150 ? null : Math.round(Math.min(100, 2 + burst * 85)),
    });
  }
  // Like the agent: at most about 150 points.
  const every = Math.ceil(samples.length / 150);
  return { intervalSeconds: interval, capacity: 300, samples: samples.filter((_, i) => (samples.length - 1 - i) % every === 0), gpuError: null };
}
