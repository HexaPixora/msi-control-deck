import { useEffect, useRef, useState } from "react";
import { Segmented } from "@/components/ui";
import { request } from "@/lib/bridge";
import { useNotify } from "@/lib/notify";
import { builtInProfiles, describe, isActive, type Profile } from "@/lib/profiles";
import type { PowerSourceSettings, Settings } from "@/lib/settings";
import type { GameModeStatus, StatusReport } from "@/lib/types";

// Power source: when the laptop is plugged in or unplugged, the tray app applies
// the profile chosen for that source. Only a real plug or unplug applies
// anything, so a change made by hand stays until the next one. While Game Mode
// runs, the new source's profile is what the end of the game puts back.

/** What the tray app reports. `seq` goes up with each change it makes, so the panel shows `message` once. */
export interface PowerSourceStatus {
  source: "pluggedIn" | "battery" | null;
  seq: number;
  message: string | null;
  warn: boolean;
}

/** Shows each switch the tray app makes as a change message; one made before the panel opened is not shown. */
export function usePowerSourceStatus() {
  const [status, setStatus] = useState<PowerSourceStatus | null>(null);
  const seen = useRef<number | null>(null);
  const notify = useNotify();

  useEffect(() => {
    let alive = true;
    const load = async () => {
      try {
        const next = await request<PowerSourceStatus | null>("power-source-status");
        if (!alive) return;
        setStatus(next);
        if (!next) return;
        if (seen.current !== null && next.seq > seen.current && next.message) notify(next.message, next.warn ? "warn" : "ok");
        seen.current = next.seq;
      } catch {
        if (alive) setStatus(null);
      }
    };
    void load();
    const timer = setInterval(() => void load(), 3000);
    return () => {
      alive = false;
      clearInterval(timer);
    };
  }, [notify]);

  return status;
}

const fallback = { pluggedIn: builtInProfiles[0], battery: builtInProfiles[2] };

function profileFor(value: PowerSourceSettings, which: "pluggedIn" | "battery", profiles: Profile[]) {
  return [...builtInProfiles, ...profiles].find((p) => p.id === value[which]) ?? fallback[which];
}

/** The group's closed summary. */
export function powerSourceSummary(value: PowerSourceSettings, profiles: Profile[]) {
  if (value.mode !== "switch") return "Keep the same on both";
  return `Plugged in: ${profileFor(value, "pluggedIn", profiles).name} · Battery: ${profileFor(value, "battery", profiles).name}`;
}

/**
 * The Home overview's value: the source, and with switching on, the profile in
 * place for it ("On battery · Quiet"), "Game Mode", or "changed by hand".
 */
export function powerSourceValue(status: StatusReport, settings: Settings, gameMode: GameModeStatus | null | undefined) {
  const plugged = status.battery?.pluggedIn;
  if (plugged === undefined) return "Unknown";
  const source = plugged ? "Plugged in" : "On battery";
  if (settings.powerSource.mode !== "switch") return source;
  if (gameMode?.active) return `${source} · Game Mode`;
  const profile = profileFor(settings.powerSource, plugged ? "pluggedIn" : "battery", settings.profiles);
  return isActive(profile, status) ? `${source} · ${profile.name}` : `${source} · changed by hand`;
}

function Row({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  return (
    <div className="flex items-center gap-3 border-b px-3 py-2.5 last:border-b-0">
      <div className="min-w-0 flex-1">
        <div className="font-medium">{title}</div>
        {hint && <div className="text-muted-foreground mt-0.5 text-[11px]">{hint}</div>}
      </div>
      {children}
    </div>
  );
}

function ProfileSelect({ label, value, profiles, onChange }: { label: string; value: Profile; profiles: Profile[]; onChange: (id: string) => void }) {
  return (
    <select
      aria-label={label}
      value={value.id}
      onChange={(e) => onChange(e.target.value)}
      className="border-input dark:bg-input/30 h-7 max-w-36 rounded-md border bg-transparent px-2 text-xs outline-none"
    >
      {[...builtInProfiles, ...profiles].map((p) => (
        <option key={p.id} value={p.id}>
          {p.name}
        </option>
      ))}
    </select>
  );
}

/** Settings › Power source. */
export function PowerSourceSettingsBlock({
  value,
  profiles,
  onChange,
}: {
  value: PowerSourceSettings;
  profiles: Profile[];
  onChange: (powerSource: PowerSourceSettings) => void;
}) {
  const set = (patch: Partial<PowerSourceSettings>) => onChange({ ...value, ...patch });
  const switching = value.mode === "switch";
  const plugged = profileFor(value, "pluggedIn", profiles);
  const battery = profileFor(value, "battery", profiles);

  return (
    <>
      <Row
        title="When I plug in or unplug"
        hint={switching ? "Applies at the next plug or unplug. A change you make by hand stays until then." : "Nothing changes when the charger goes in or out."}
      >
        <div className="w-44">
          <Segmented
            label="When I plug in or unplug"
            value={value.mode}
            onChange={(mode) => set({ mode })}
            options={[
              { value: "same", label: "Same on both" },
              { value: "switch", label: "Switch" },
            ]}
          />
        </div>
      </Row>
      {switching && (
        <div className="enter">
          <Row title="Plugged in" hint={describe(plugged)}>
            <ProfileSelect label="Profile when plugged in" value={plugged} profiles={profiles} onChange={(pluggedIn) => set({ pluggedIn })} />
          </Row>
          <Row title="On battery" hint={describe(battery)}>
            <ProfileSelect label="Profile on battery" value={battery} profiles={profiles} onChange={(battery) => set({ battery })} />
          </Row>
          <div className="text-muted-foreground px-3 py-2 text-[11px]">While Game Mode runs it stays in charge; the profile for the new source applies when the game ends.</div>
        </div>
      )}
    </>
  );
}
