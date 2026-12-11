import { BatteryCharging, BatteryMedium, PlugZap } from "lucide-react";
import { BatteryHealth, formatMinutes } from "@/Battery";
import { Progress, Section, Segmented } from "@/components/ui";
import { GraphicsSection } from "@/Graphics";
import { PowerSourceSettingsBlock } from "@/PowerSource";
import { FirmwareMissing, UnverifiedNotice } from "@/Home";
import type { BatteryNow, BatteryState } from "@/lib/battery";
import type { Run } from "@/lib/controls";
import { applyCharge, chargeOptions, currentCharge } from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";

/** Level and charging state now, a mark where the charge limit stops it, and the health figures from Windows. */
function BatteryLevel({ status, battery, browser }: { status: StatusReport; battery: BatteryNow | null; browser: BatteryState | null }) {
  const report = status.battery;
  const limit = status.firmware.state?.chargeLimitPercent ?? null;
  const state = !battery ? "Unknown" : battery.charging ? "Charging" : battery.pluggedIn ? "Plugged in, not charging" : "On battery";
  // The agent's figures below already give the time; the browser's are only for when it has none.
  const time =
    report || !browser
      ? null
      : browser.charging && browser.minutesToFull != null
        ? `Full in about ${formatMinutes(browser.minutesToFull)}`
        : !browser.charging && browser.minutesToEmpty != null
          ? `About ${formatMinutes(browser.minutesToEmpty)} left`
          : null;

  return (
    <Section
      icon={battery?.charging ? <BatteryCharging /> : <BatteryMedium />}
      title="Battery"
      aside={<span className={battery?.charging ? "text-ok" : undefined}>{state}</span>}
    >
      {battery ? (
        <>
          <div className="flex items-baseline gap-2 tabular-nums">
            <span className="text-[26px] leading-none font-semibold">{battery.percent}%</span>
            {time && <span className="text-muted-foreground text-xs">{time}</span>}
          </div>
          <div className="relative mt-2.5">
            <Progress label="Battery level" value={battery.percent} tone={battery.percent <= 15 && !battery.pluggedIn ? "warn" : "ok"} />
            {limit != null && limit < 100 && (
              <span
                className="bg-foreground absolute -top-[3px] h-3 w-0.5 rounded-full"
                style={{ left: `calc(${limit}% - 1px)` }}
                title={`Charging stops at ${limit}%`}
                aria-hidden
              />
            )}
          </div>
        </>
      ) : (
        !report && <div className="text-muted-foreground text-xs">Windows does not report the battery level here.</div>
      )}
      {report && (
        <div className="-mx-1 mt-1">
          <BatteryHealth battery={report} chargeLimitPercent={limit} />
        </div>
      )}
    </Section>
  );
}

export function BatteryView({
  status,
  battery,
  browser,
  settings,
  onSettings,
  busy,
  run,
}: {
  status: StatusReport;
  battery: BatteryNow | null;
  browser: BatteryState | null;
  settings: Settings;
  onSettings: (patch: Partial<Settings>) => void;
  busy: string | null;
  run: Run;
}) {
  const state = status.firmware.state;
  const source = (
    <Section icon={<PlugZap />} title="Power source" flush>
      <div className="border-t">
        <PowerSourceSettingsBlock value={settings.powerSource} profiles={settings.profiles} onChange={(powerSource) => onSettings({ powerSource })} />
      </div>
    </Section>
  );
  // Level and health come from Windows, so they show even when the firmware cannot be read.
  if (!state)
    return (
      <>
        <FirmwareMissing status={status} />
        <div className="grid grid-cols-2 items-start gap-3">
          <BatteryLevel status={status} battery={battery} browser={browser} />
          {source}
        </div>
      </>
    );

  return (
    <>
      <UnverifiedNotice status={status} />
      <div className="grid grid-cols-2 gap-3">
        <BatteryLevel status={status} battery={battery} browser={browser} />
        <Section icon={<BatteryCharging />} title="Charge limit">
          <Segmented
            label="Charge limit"
            value={currentCharge(status)}
            disabled={busy !== null}
            options={chargeOptions}
            onChange={(charge) => void run("charge", () => applyCharge(charge, status), `Charge limit set to ${charge}%`)}
          />
          <div className="text-muted-foreground mt-2 text-xs">
            {state.chargeLimitPercent == null
              ? "The charge limit is switched off in the firmware."
              : state.chargeLimitPercent >= 100
                ? "Charges to full. A lower limit helps the battery last longer if you work plugged in."
                : `Stops charging at ${state.chargeLimitPercent}%.`}
          </div>
        </Section>
        {source}
        <GraphicsSection />
      </div>
    </>
  );
}
