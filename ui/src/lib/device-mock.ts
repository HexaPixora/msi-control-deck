import type { DeviceInfoReply } from "./types";

// Sample drive health and laptop details for the browser preview. Every value
// is made up; none comes from a real machine. Open the dev page with ?drivebad
// to see a failing drive, ?drivenone for one whose counters are not read, and
// ?drivesome for one that reports only part of them.

const GB = 1024 ** 3;

export function deviceInfoSample(): DeviceInfoReply {
  const query = new URLSearchParams(location.search);
  const bad = query.has("drivebad");
  const none = query.has("drivenone");
  const some = none || query.has("drivesome");
  return {
    device: {
      drives: [
        {
          model: "Sample NVMe SSD 1TB",
          sizeBytes: 1_000_204_886_016,
          bus: "NVMe",
          kind: "SSD",
          health: bad ? "Unhealthy" : "Healthy",
          firmwareVersion: "1.0",
          isSystem: true,
          temperatureC: none ? null : bad ? 78 : 44,
          temperatureLimitC: 70,
          wearPercent: some ? null : bad ? 104 : 12,
          powerOnHours: some ? null : 6_420,
          readErrors: some ? null : bad ? 2 : 0,
          writeErrors: some ? null : 0,
          volumes: [
            { letter: "C:", label: null, sizeBytes: 300 * GB, freeBytes: 24 * GB, freePercent: 8, verdict: "Warn" },
            { letter: "E:", label: "Data", sizeBytes: 630 * GB, freeBytes: 211 * GB, freePercent: 33.5, verdict: "Good" },
          ],
          warnings: bad
            ? [
                { level: "Bad", text: "Windows reports this drive as failing. Back up your files now." },
                { level: "Bad", text: "The drive has used up its rated life (104%). Back up your files and plan a replacement." },
                { level: "Warn", text: "The drive is hot (78 °C; it is meant to stay under 70 °C)." },
                { level: "Warn", text: "The drive has recorded 2 read or write errors it could not fix. Back up your files." },
                { level: "Warn", text: "C: is getting full: 24.0 GB free (8%)." },
              ]
            : [{ level: "Warn", text: "C: is getting full: 24.0 GB free (8%)." }],
          verdict: bad ? "Bad" : "Warn",
          note: none ? "Temperature, wear, hours and errors are not read in this version." : null,
        },
      ],
      drivesError: null,
      about: {
        manufacturer: "Sample Maker",
        model: "Sample Laptop 15",
        board: "SB-0001",
        sku: "0001.1",
        biosVersion: "SAMPLE.101",
        biosDate: "2025-03-14",
        biosVendor: "Sample BIOS Co.",
        controllerVersion: "SAMPLE-EC.1",
        cpu: { name: "Sample CPU 12-core", cores: 12, threads: 16 },
        memory: {
          totalBytes: 32 * GB,
          slotsUsed: 2,
          slotsTotal: 2,
          speedMts: 4800,
          ratedMts: 5600,
          modules: [
            { slot: "DIMM A", sizeBytes: 16 * GB, maker: "Maker A", partNumber: "SAMPLE-16G-A", speedMts: 4800, ratedMts: 5600 },
            { slot: "DIMM B", sizeBytes: 16 * GB, maker: "Maker B", partNumber: "SAMPLE-16G-B", speedMts: 4800, ratedMts: 5600 },
          ],
        },
        gpus: [
          { name: "Sample Integrated Graphics", driverVersion: "31.0.100.1000", vendorVersion: null, driverDate: "2025-01-20", memoryBytes: 2 * GB },
          { name: "Sample Discrete GPU 8GB", driverVersion: "32.0.15.6094", vendorVersion: "560.94", driverDate: "2025-02-11", memoryBytes: 8 * GB },
        ],
        windows: { edition: "Windows 11 Pro", release: "25H2", build: "26200.1000", architecture: "64-bit" },
        batteryDesignWh: 60,
        batteryFullWh: 51.3,
        agentVersion: "sample",
        // Obviously fake: the toggle needs something to show.
        serials: { system: "SAMPLE-SERIAL-0000", board: "SAMPLE-BOARD-0000" },
      },
      aboutError: null,
      readAt: new Date().toISOString(),
    },
    deviceError: null,
    displays: [
      { name: "Built-in display", builtIn: true, width: 2560, height: 1440, refreshHz: 165 },
      { name: "Sample Monitor 27", builtIn: false, width: 3840, height: 2160, refreshHz: 60 },
    ],
    trayVersion: "sample",
  };
}
