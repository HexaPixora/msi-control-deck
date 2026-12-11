import { CircleAlert, HardDrive, TriangleAlert } from "lucide-react";
import { Figure } from "@/Battery";
import { Badge, Progress, Section } from "@/components/ui";
import { formatDriveSize, formatHours, useDeviceInfo } from "@/lib/device";
import type { DriveReport, DriveVerdict, VolumeReport } from "@/lib/types";
import { cn, formatBytes } from "@/lib/utils";

const verdictBadge: Record<DriveVerdict, { label: string; variant: "ok" | "warn" | "destructive" }> = {
  Good: { label: "Healthy", variant: "ok" },
  Warn: { label: "Needs a look", variant: "warn" },
  Bad: { label: "Act now", variant: "destructive" },
};

const tone = (verdict: DriveVerdict) => (verdict === "Bad" ? "text-destructive" : verdict === "Warn" ? "text-warn" : undefined);

function Volume({ volume }: { volume: VolumeReport }) {
  const used = volume.sizeBytes > 0 ? 100 - volume.freePercent : 0;
  return (
    <div className="px-1">
      <div className="flex items-baseline justify-between gap-2 text-[11px]">
        <span className="truncate font-medium">
          {volume.letter}
          {volume.label && <span className="text-muted-foreground font-normal"> {volume.label}</span>}
        </span>
        <span className={cn("text-muted-foreground shrink-0 tabular-nums", tone(volume.verdict))}>
          {formatBytes(volume.freeBytes)} free of {formatBytes(volume.sizeBytes)}
        </span>
      </div>
      <div className="mt-1">
        <Progress label={`${volume.letter} used`} value={used} tone={volume.verdict === "Bad" ? "destructive" : volume.verdict === "Warn" ? "warn" : "default"} />
      </div>
    </div>
  );
}

function Drive({ drive }: { drive: DriveReport }) {
  const badge = verdictBadge[drive.verdict];
  const errorsKnown = drive.readErrors != null || drive.writeErrors != null;
  const errors = (drive.readErrors ?? 0) + (drive.writeErrors ?? 0);
  const figures = drive.temperatureC != null || drive.wearPercent != null || drive.powerOnHours != null || errorsKnown;

  return (
    <div className="border-t px-3 py-2.5 first:border-t-0">
      <div className="flex items-center gap-2 px-1">
        <div className="min-w-0 flex-1">
          <div className="truncate font-medium" title={drive.firmwareVersion ? `Firmware ${drive.firmwareVersion}` : undefined}>
            {drive.model}
          </div>
          <div className="text-muted-foreground text-[11px]">
            {formatDriveSize(drive.sizeBytes)} {drive.bus} {drive.kind}
            {drive.isSystem && " · Windows drive"}
          </div>
        </div>
        <Badge variant={badge.variant}>{badge.label}</Badge>
      </div>

      {drive.warnings.length > 0 && (
        <ul className="mt-2 flex flex-col gap-1 px-1">
          {drive.warnings.map((w) => (
            <li key={w.text} className={cn("flex items-start gap-1.5 text-[11px] leading-snug", tone(w.level))}>
              {w.level === "Bad" ? <CircleAlert className="mt-px size-3 shrink-0" aria-hidden /> : <TriangleAlert className="mt-px size-3 shrink-0" aria-hidden />}
              <span>{w.text}</span>
            </li>
          ))}
        </ul>
      )}

      {figures && (
        <div className="mt-2 grid grid-cols-4 gap-2 px-1">
          <Figure
            label="Temperature"
            value={drive.temperatureC != null ? `${drive.temperatureC} °C` : "—"}
            detail={drive.temperatureC != null ? `Limit ${drive.temperatureLimitC} °C` : "Not reported"}
            tone={drive.temperatureC != null && drive.temperatureC >= drive.temperatureLimitC ? "text-warn" : undefined}
          />
          <Figure
            label="Wear"
            value={drive.wearPercent != null ? `${drive.wearPercent}%` : "—"}
            detail={drive.wearPercent != null ? "Of rated life" : "Not reported"}
            title="Share of the drive's rated life used. Drives often keep working past 100%, but plan a replacement."
            tone={drive.wearPercent != null && drive.wearPercent >= 80 ? (drive.wearPercent >= 100 ? "text-destructive" : "text-warn") : undefined}
          />
          <Figure
            label="Powered on"
            value={drive.powerOnHours != null ? formatHours(drive.powerOnHours) : "—"}
            detail={drive.powerOnHours != null ? `${drive.powerOnHours.toLocaleString()} h` : "Not reported"}
          />
          <Figure
            label="Errors"
            value={!errorsKnown ? "—" : errors === 0 ? "None" : errors.toLocaleString()}
            detail={errorsKnown ? "Read and write" : "Not reported"}
            title="Read and write errors the drive could not fix."
            tone={errors > 0 ? "text-warn" : undefined}
          />
        </div>
      )}

      {drive.note && <div className="text-muted-foreground mt-1 px-1 text-[10.5px]">{drive.note}</div>}

      {drive.volumes.length > 0 && (
        <div className="mt-2.5 flex flex-col gap-2">
          {drive.volumes.map((v) => (
            <Volume key={v.letter} volume={v} />
          ))}
        </div>
      )}
    </div>
  );
}

/** Health, wear, temperature and free space of each internal drive. Read-only; replaces MSI Center's disk check. */
export function StorageSection() {
  const { reply, error } = useDeviceInfo();
  const drives = reply?.device?.drives;
  const problem = error ?? reply?.deviceError ?? reply?.device?.drivesError;
  const worst = drives?.reduce<DriveVerdict>((w, d) => (d.verdict === "Bad" || w === "Bad" ? "Bad" : d.verdict === "Warn" || w === "Warn" ? "Warn" : "Good"), "Good");

  return (
    <Section
      icon={<HardDrive />}
      title="Storage"
      aside={drives && drives.length > 1 && worst ? <Badge variant={verdictBadge[worst].variant}>{verdictBadge[worst].label}</Badge> : undefined}
      flush
    >
      {drives && drives.length > 0 ? (
        drives.map((d) => <Drive key={d.model + d.sizeBytes} drive={d} />)
      ) : (
        <div className="text-muted-foreground border-t px-4 py-2.5 text-[11px]">
          {problem
            ? problem.includes("unknown command")
              ? "Drive health needs the newer background service. Update Control Deck to see it."
              : `Drive health is unavailable: ${problem}`
            : reply
              ? "Windows lists no internal drives."
              : "Reading the drives…"}
        </div>
      )}
    </Section>
  );
}
