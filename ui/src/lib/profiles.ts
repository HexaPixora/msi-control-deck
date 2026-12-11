import { request } from "./bridge";
import type { FirmwareWriteResult, StatusReport } from "./types";

export type ModeArg = "highest" | "balanced" | "low-power";

/** off: fans normal, rule off. auto: the temperature rule decides. max: Cooler Boost on all the time. */
export type Cooling = "off" | "auto" | "max";

/** Windows "Maximum processor state", mains and battery. 99 switches Turbo Boost off. */
export type CpuLimit = "100" | "99" | "80" | "60";

/** Battery charge ceiling in the firmware: MSI's three choices. */
export type ChargeLimit = "100" | "80" | "60";

export interface Profile {
  id: string;
  name: string;
  mode: ModeArg;
  cooling: Cooling;
  /** Missing in profiles saved before the CPU cap existed: those leave it as it is. */
  cpu?: CpuLimit;
}

export const builtInProfiles: Profile[] = [
  { id: "performance", name: "Performance", mode: "highest", cooling: "auto", cpu: "100" },
  { id: "balanced", name: "Balanced", mode: "balanced", cooling: "auto", cpu: "99" },
  { id: "quiet", name: "Quiet", mode: "low-power", cooling: "off", cpu: "80" },
];

export const cpuOptions: { value: CpuLimit; label: string; hint: string }[] = [
  { value: "100", label: "Turbo", hint: "No cap. The CPU may boost above its base clock. Fastest, hottest." },
  { value: "99", label: "No turbo", hint: "Stays at or below the base clock. Much cooler and quieter, a little slower." },
  { value: "80", label: "80%", hint: "Capped at 80% of the base clock." },
  { value: "60", label: "60%", hint: "Capped at 60% of the base clock. Coolest, for light work." },
];

export const chargeOptions: { value: ChargeLimit; label: string; hint: string }[] = [
  { value: "100", label: "100%", hint: "MSI: Best for Mobility. Charges to full." },
  { value: "80", label: "80%", hint: "MSI: Balanced. Stops charging at 80%." },
  { value: "60", label: "60%", hint: "MSI: Best for Battery. Stops at 60%, for a laptop that is nearly always plugged in." },
];

export const modeOptions: { value: ModeArg; state: string; label: string; hint: string }[] = [
  { value: "highest", state: "Highest", label: "Extreme", hint: "Full performance, Windows power mode Best performance" },
  { value: "balanced", state: "Middle", label: "Balanced", hint: "Middle performance, Windows power mode Balanced" },
  { value: "low-power", state: "LowPower", label: "Silent", hint: "Low power and quieter, Windows power mode Best power efficiency" },
];

export const coolingOptions: { value: Cooling; label: string; hint: string }[] = [
  { value: "off", label: "Normal", hint: "Fans follow the firmware. Cooler Boost off." },
  { value: "auto", label: "Auto", hint: "Cooler Boost turns on and off by temperature." },
  { value: "max", label: "Max", hint: "Cooler Boost on all the time." },
];

export function describe(profile: Profile) {
  const mode = modeOptions.find((m) => m.value === profile.mode)?.label ?? profile.mode;
  const cooling = coolingOptions.find((c) => c.value === profile.cooling)?.label ?? profile.cooling;
  const cpu = cpuOptions.find((c) => c.value === profile.cpu)?.label;
  return cpu ? `${mode} · ${cooling} cooling · ${cpu}` : `${mode} · ${cooling} cooling`;
}

/** The cap Windows holds now, when mains and battery agree on one of the offered values. */
export function currentCpu(status: StatusReport): CpuLimit | null {
  const ac = status.cpu?.maxStateAcPercent;
  if (ac == null || ac !== status.cpu?.maxStateDcPercent) return null;
  return cpuOptions.find((c) => c.value === String(ac))?.value ?? null;
}

export function currentCharge(status: StatusReport): ChargeLimit | null {
  const percent = status.firmware.state?.chargeLimitPercent;
  return chargeOptions.find((c) => c.value === String(percent))?.value ?? null;
}

export async function applyCpu(cpu: CpuLimit, status: StatusReport): Promise<string | null> {
  if (currentCpu(status) === cpu) return null;
  const result = await request<{ applied: boolean; message: string }>("cpu-limit", cpu);
  return result.applied ? null : result.message;
}

export async function applyCharge(charge: ChargeLimit, status: StatusReport): Promise<string | null> {
  if (currentCharge(status) === charge) return null;
  const result = await request<FirmwareWriteResult>("charge-limit", charge);
  return result.applied ? null : result.message;
}

export function currentMode(status: StatusReport): ModeArg | null {
  return modeOptions.find((m) => m.state === status.firmware.state?.performanceMode)?.value ?? null;
}

export function currentCooling(status: StatusReport): Cooling | null {
  const state = status.firmware.state;
  if (!state) return null;
  if (status.autoBoost?.settings.enabled) return "auto";
  return state.coolerBoost ? "max" : "off";
}

export function isActive(profile: Profile, status: StatusReport) {
  return (
    currentMode(status) === profile.mode &&
    currentCooling(status) === profile.cooling &&
    (profile.cpu === undefined || currentCpu(status) === profile.cpu)
  );
}

/** Sets the cooling choice. Returns a problem to show, or null. */
export async function applyCooling(cooling: Cooling, status: StatusReport): Promise<string | null> {
  const rule = status.autoBoost;
  const wantRule = cooling === "auto";
  if (rule && rule.settings.enabled !== wantRule) {
    const saved = await request<{ applied: boolean; message: string }>("auto-boost-set", JSON.stringify({ ...rule.settings, enabled: wantRule }));
    if (!saved.applied) return saved.message;
  }

  // In auto the rule decides; a boost that was switched on by hand is handed back first.
  if (cooling === "auto" && (!status.firmware.state?.coolerBoost || rule?.active)) return null;
  const wantBoost = cooling === "max";
  if (status.firmware.state?.coolerBoost === wantBoost) return null;
  const result = await request<FirmwareWriteResult>("cooler-boost", wantBoost ? "on" : "off");
  return result.applied ? null : result.message;
}

export async function applyMode(mode: ModeArg, status: StatusReport, pairPower: boolean): Promise<string | null> {
  if (currentMode(status) === mode) return null;
  const result = await request<FirmwareWriteResult>("performance-mode", pairPower ? mode : `${mode};firmware-only`);
  return result.applied ? null : result.message;
}

export async function applyProfile(profile: Profile, status: StatusReport, pairPower: boolean): Promise<string | null> {
  return (
    (await applyMode(profile.mode, status, pairPower)) ??
    (await applyCooling(profile.cooling, status)) ??
    (profile.cpu ? await applyCpu(profile.cpu, status) : null)
  );
}
