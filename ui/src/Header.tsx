import { LoaderCircle, Pencil } from "lucide-react";
import { useElapsed, type LagDetective } from "@/LagReport";
import { gameTitle } from "@/lib/games";
import { clock } from "@/lib/lag";
import { Button } from "@/components/ui";
import type { Run } from "@/lib/controls";
import { applyProfile, builtInProfiles, describe, isActive, type Profile } from "@/lib/profiles";
import type { Settings } from "@/lib/settings";
import type { StatusReport } from "@/lib/types";
import { cn } from "@/lib/utils";

/** The lag detective's badge while it records: a running clock, and one click to the report. */
export function RecordingBadge({ lag, onOpen }: { lag: LagDetective; onOpen: () => void }) {
  const status = lag.status;
  const elapsed = useElapsed(status?.recording ? status.startedAt : null);
  if (!status?.recording) return null;
  return (
    <button
      onClick={onOpen}
      title="The lag detective is recording. Open it on the Performance tab."
      className="border-destructive/30 bg-destructive/10 hover:bg-destructive/15 inline-flex h-[22px] max-w-full min-w-0 items-center gap-1.5 rounded-md border px-2 text-xs font-medium transition-colors"
    >
      <span aria-hidden className="bg-destructive size-1.5 shrink-0 animate-pulse rounded-full" />
      <span className="shrink-0 tabular-nums">Recording {clock(elapsed)}</span>
      <span className="text-muted-foreground truncate">· {status.mode === "auto" && status.game ? gameTitle(status.game) : "until you stop it"}</span>
    </button>
  );
}

/**
 * Small badges for things running now, beside the page title. Hidden while empty.
 * Holds the lag detective's RecordingBadge and Game Mode's GameModeBadge.
 */
export function RunningBadges({ children }: { children: React.ReactNode }) {
  return (
    <div aria-label="Running now" className="flex min-w-0 gap-1.5 empty:hidden">
      {children}
    </div>
  );
}

/** Every profile in one row, on every page. The active one is marked; picking another applies it. */
export function ProfilePicker({
  status,
  settings,
  busy,
  run,
  onEdit,
}: {
  status: StatusReport;
  settings: Settings;
  busy: string | null;
  run: Run;
  onEdit: () => void;
}) {
  const profiles: Profile[] = [...builtInProfiles, ...settings.profiles];
  return (
    <div className="ml-auto flex min-w-0 items-center gap-2">
      <span className="text-muted-foreground text-xs">Profile</span>
      <div role="radiogroup" aria-label="Profile" className="no-scrollbar bg-muted flex min-w-0 gap-0.5 overflow-x-auto rounded-lg p-[3px]">
        {profiles.map((profile) => {
          const active = isActive(profile, status);
          return (
            <button
              key={profile.id}
              role="radio"
              aria-checked={active}
              disabled={busy !== null}
              title={describe(profile)}
              onClick={() => !active && void run(profile.id, () => applyProfile(profile, status, settings.pairWindowsPowerMode), `${profile.name} profile applied`)}
              className={cn(
                "focus-inset flex h-7 shrink-0 items-center gap-1.5 rounded-md px-3 font-medium whitespace-nowrap transition-colors disabled:opacity-60",
                active ? "bg-brand text-brand-foreground shadow-sm" : "text-muted-foreground hover:text-foreground",
              )}
            >
              {busy === profile.id && <LoaderCircle className="size-3 animate-spin" aria-hidden />}
              {profile.name}
            </button>
          );
        })}
      </div>
      <Button variant="outline" onClick={onEdit} aria-label="Edit profiles">
        <Pencil className="size-3" aria-hidden />
        Edit
      </Button>
    </div>
  );
}
