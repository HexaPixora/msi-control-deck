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

const savedKey = "cd-update-check";
const autoCheckEveryMs = 7 * 24 * 60 * 60 * 1000;

function readSaved(): { status: UpdateStatus; at: number } | null {
  try {
    const value = JSON.parse(localStorage.getItem(savedKey) ?? "null");
    return value && typeof value.at === "number" && value.status ? value : null;
  } catch {
    return null;
  }
}

function ago(at: number) {
  const hours = Math.floor((Date.now() - at) / 3_600_000);
  if (hours < 1) return "just now";
  if (hours < 24) return `${hours} h ago`;
  const days = Math.floor(hours / 24);
  return days === 1 ? "yesterday" : `${days} days ago`;
}

/** Update state for the Settings tab. Checks by itself at most once a week. */
export function useUpdates() {
  const saved = readSaved();
  const [status, setStatus] = useState<UpdateStatus | null>(saved?.status ?? null);
  const [checkedAt, setCheckedAt] = useState<number | null>(saved?.at ?? null);
  const [busy, setBusy] = useState<"checking" | "installing" | null>(null);
  const [note, setNote] = useState<string | null>(null);

  const check = useCallback(async () => {
    setBusy("checking");
    setNote(null);
    try {
      const next = await request<UpdateStatus>("update-check", undefined, 70000);
      setStatus(next);
      setCheckedAt(Date.now());
      localStorage.setItem(savedKey, JSON.stringify({ status: next, at: Date.now() }));
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
    }
  }, []);

  // Releases are rare, so the app asks by itself at most once a week. The Check button asks now.
  useEffect(() => {
    if (!saved || Date.now() - saved.at > autoCheckEveryMs) void check();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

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
        : status?.available
          ? `Version ${status.latest} is available.`
          : status?.error
            ? status.error
            : status
              ? `You have the newest version. Checked ${checkedAt ? ago(checkedAt) : "just now"}.`
              : "Not checked yet.";

  return { status, busy, note, line, check, install };
}

export type Updates = ReturnType<typeof useUpdates>;

export function updatesSummary({ status, busy }: Updates) {
  if (busy === "checking") return "Checking…";
  if (status?.available) return `Version ${status.latest} is available`;
  return status?.current ? `Version ${status.current}` : "Not checked yet";
}

export function UpdatesBody({ updates }: { updates: Updates }) {
  const { status, busy, note, line, check, install } = updates;
  return (
    <>
      <div className="flex items-center gap-3 px-3 py-2.5">
        <div className="min-w-0 flex-1">
          <div className="font-medium">Control Deck {status?.current ?? ""}</div>
          <div className="text-muted-foreground mt-0.5 flex items-center gap-1.5 text-[11px]" aria-live="polite">
            {busy && <LoaderCircle className="size-3 animate-spin" />}
            {line}
          </div>
        </div>
        {status?.available ? (
          <Button variant="outline" className="h-7 shrink-0 px-2.5" disabled={busy !== null} onClick={() => void install()}>
            Update now
          </Button>
        ) : (
          <Button variant="outline" className="h-7 shrink-0 px-2.5" disabled={busy !== null} onClick={() => void check()}>
            Check
          </Button>
        )}
      </div>
      {status?.available && !note && (
        <div className="text-muted-foreground border-t px-3 py-2 text-[11px]">
          Windows will ask for approval once. The panel closes during the update and reopens by itself.
        </div>
      )}
      {note && <div className="border-t px-3 py-2 text-[11px]">{note}</div>}
    </>
  );
}
