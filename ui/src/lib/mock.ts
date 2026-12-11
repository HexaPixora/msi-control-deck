import type { AppInfo, ServiceInfo, StatusReport } from "./types";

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
    "performance-mode": command !== "performance-mode" ? null : (() => {
      status.firmware.state!.performanceMode = _arg === "highest" ? "Highest" : _arg === "balanced" ? "Middle" : "LowPower";
      return { applied: true, message: "Performance mode changed." };
    })(),
    "get-settings": { settings: JSON.parse(localStorage.getItem("cd-settings") ?? "{}"), autostart: localStorage.getItem("cd-autostart") !== "off" },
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
    "update-check": { current: "0.7.1", latest: "0.8.0", available: true, notes: null, error: null },
    "update-install": { started: true, message: "Installing 0.8.0. Control Deck will reopen when it is done." },
    "free-memory": { freed: true, message: "Freed 2.1 GB.", freedBytes: 2.1 * GB, failures: [] },
    "stop-service": { stopped: true, message: `${_arg} stopped.` },
  };
  // Open the dev page with ?slow to hold answers back and look at the loading states.
  const slow = new URLSearchParams(location.search).has("slow") ? 2500 : 0;
  return new Promise((resolve) =>
    setTimeout(() => resolve(data[command] ?? null), slow + (command.includes("stop") || command === "free-memory" ? 700 : 120)),
  );
}
