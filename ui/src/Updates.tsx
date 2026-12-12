import { LoaderCircle } from "lucide-react";
import { useCallback, useEffect, useState } from "react";
import { Button } from "@/components/ui";
import { request } from "@/lib/bridge";

interface UpdateStatus {
  current: string;
  latest: string | null;
  available: boolean;
  notes: string | null;
  error: string | null;
}

interface UpdateInstallResult {
  started: boolean;
  message: string;
}

/**
 * What the last check found. The running version is not part of it: that always
 * comes from the app itself, or an update would leave the old number on screen.
 */
interface SavedCheck {
  latest: string | null;
  error: string | null;
  at: number;
  /** The version that asked. After an update the answer is out of date. */
  askedBy: string;
}

const savedKey = "cd-last-update-check";
const autoCheckEveryMs = 7 * 24 * 60 * 60 * 1000;
const hourMs = 60 * 60 * 1000;

function readSaved(): SavedCheck | null {
  try {
    const value = JSON.parse(localStorage.getItem(savedKey) ?? "null");
    return value && typeof value.at === "number" && typeof value.askedBy === "string" ? value : null;
  } catch {
    return null;
  }
}

function isNewer(candidate: string, current: string) {
  const a = candidate.split(".").map(Number);
  const b = current.split(".").map(Number);
  for (let i = 0; i < 3; i++) if ((a[i] ?? 0) !== (b[i] ?? 0)) return (a[i] ?? 0) > (b[i] ?? 0);
  return false;
}

function ago(at: number) {
  const hours = Math.floor((Date.now() - at) / 3_600_000);
  if (hours < 1) return "just now";
  if (hours < 24) return `${hours} h ago`;
  const days = Math.floor(hours / 24);
  return days === 1 ? "yesterday" : `${days} days ago`;
}

/**
 * Update state for the sidebar and Settings. `current` is the running app's own version.
 * Checks by itself at most once a week, and once after every update.
 */
export function useUpdates(current: string | null) {
  const [saved, setSaved] = useState<SavedCheck | null>(readSaved);
  const last = saved && saved.askedBy === current ? saved : null;
  const latest = last?.latest ?? null;
  const available = latest !== null && current !== null && isNewer(latest, current);
  const [busy, setBusy] = useState<"checking" | "installing" | null>(null);
  const [note, setNote] = useState<string | null>(null);

  const check = useCallback(async () => {
    setBusy("checking");
    setNote(null);
    try {
      const next = await request<UpdateStatus>("update-check", undefined, 70000);
      const found: SavedCheck = { latest: next.latest, error: next.error, at: Date.now(), askedBy: next.current };
      setSaved(found);
      localStorage.setItem(savedKey, JSON.stringify(found));
      localStorage.removeItem("cd-update-check"); // Written before 1.1.1, with the old version in it.
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
    }
  }, []);

  // Releases are rare, so the app asks by itself at most once a week. The Check button asks now.
  // The window can stay open in the tray for weeks, so whether a week has passed is looked at every hour.
  useEffect(() => {
    if (current === null) return;
    const checkWhenDue = () => {
      const before = readSaved();
      // A check that failed is tried again after an hour instead of a week.
      const wait = before?.error ? hourMs : autoCheckEveryMs;
      if (!before || before.askedBy !== current || Date.now() - before.at >= wait) void check();
    };
    checkWhenDue();
    const timer = setInterval(checkWhenDue, hourMs);
    return () => clearInterval(timer);
  }, [current, check]);

  const install = async () => {
    setBusy("installing");
    setNote(null);
    try {
      const result = await request<UpdateInstallResult>("update-install", undefined, 180000);
      setNote(result.message);
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
    }
  };

  const line =
    busy === "checking"
      ? "Checking for a newer version…"
      : busy === "installing"
        ? "Downloading and checking the update…"
        : available
          ? `Version ${latest} is available.`
          : last?.error
            ? last.error
            : last
              ? `You have the newest version. Checked ${ago(last.at)}.`
              : "Not checked yet.";

  return { current, available, busy, note, line, check, install };
}

export type Updates = ReturnType<typeof useUpdates>;

export function UpdatesBody({ updates }: { updates: Updates }) {
  const { current, available, busy, note, line, check, install } = updates;
  return (
    <>
      <div className="flex items-center gap-3 px-4 py-2.5">
        <div className="min-w-0 flex-1">
          <div className="font-medium">Control Deck {current ?? ""}</div>
          <div className="text-muted-foreground mt-0.5 flex items-center gap-1.5 text-xs" aria-live="polite">
            {busy && <LoaderCircle className="size-3 animate-spin" />}
            {line}
          </div>
        </div>
        {available ? (
          <Button variant="outline" className="h-7 shrink-0 px-2.5" disabled={busy !== null} onClick={() => void install()}>
            Update now
          </Button>
        ) : (
          <Button variant="outline" className="h-7 shrink-0 px-2.5" disabled={busy !== null} onClick={() => void check()}>
            Check
          </Button>
        )}
      </div>
      {available && !note && (
        <div className="text-muted-foreground border-t px-4 py-2 text-xs">
          Windows will ask for approval once. The window closes during the update and reopens by itself.
        </div>
      )}
      {note && <div className="border-t px-4 py-2 text-xs">{note}</div>}
    </>
  );
}
