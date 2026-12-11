import { BatteryCharging, BatteryMedium, PlugZap } from "lucide-react";
import { Progress, Section, Segmented } from "@/components/ui";
import { GraphicsSection } from "@/Graphics";
import { FirmwareMissing, UnverifiedNotice } from "@/Home";
import { formatMinutes, type BatteryState } from "@/lib/battery";
import type { Run } from "@/lib/controls";
import { applyCharge, chargeOptions, currentCharge } from "@/lib/profiles";
import type { StatusReport } from "@/lib/types";

/** Level and charging state now, with a mark where the charge limit stops it. */
function BatteryLevel({ battery, limit }: { battery: BatteryState | null; limit: number | null }) {
  const state = !battery ? "Unknown" : battery.charging ? "Charging" : "On battery";
  const time = !battery
    ? null
    : battery.charging && battery.minutesToFull != null
      ? `Full in about ${formatMinutes(battery.minutesToFull)}`
      : !battery.charging && battery.minutesToEmpty != null
        ? `About ${formatMinutes(battery.minutesToEmpty)} left`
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
            {time && <span className="text-muted-foreground text-[11px]">{time}</span>}
          </div>
          <div className="relative mt-2.5">
            <Progress label="Battery level" value={battery.percent} tone={battery.percent <= 15 && !battery.charging ? "warn" : "ok"} />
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
        <div className="text-muted-foreground text-[11px]">Windows does not report the battery level here.</div>
      )}
    </Section>
  );
}

export function BatteryView({ status, battery, busy, run }: { status: StatusReport; battery: BatteryState | null; busy: string | null; run: Run }) {
  const state = status.firmware.state;
  if (!state) return <FirmwareMissing status={status} />;

  return (
    <>
      <UnverifiedNotice status={status} />
      <BatteryLevel battery={battery} limit={state.chargeLimitPercent} />

      <Section icon={<PlugZap />} title="Charge limit">
        <Segmented
          label="Charge limit"
          value={currentCharge(status)}
          disabled={busy !== null}
          options={chargeOptions}
          onChange={(charge) => void run("charge", () => applyCharge(charge, status), `Charge limit set to ${charge}%`)}
        />
        <div className="text-muted-foreground mt-2 text-[11px]">
          {state.chargeLimitPercent == null
            ? "The charge limit is switched off in the firmware."
            : state.chargeLimitPercent >= 100
              ? "Charges to full. A lower limit helps the battery last longer if you work plugged in."
              : `Stops charging at ${state.chargeLimitPercent}%.`}
        </div>
      </Section>

      <GraphicsSection />
    </>
  );
}
