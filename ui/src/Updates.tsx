import { LoaderCircle } from "lucide-react";
import { useCallback, useEffect, useState } from "react";
import { Button, Card } from "@/components/ui";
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

export function UpdatesSection() {
  const [status, setStatus] = useState<UpdateStatus | null>(null);
  const [busy, setBusy] = useState<"checking" | "installing" | null>("checking");
  const [note, setNote] = useState<string | null>(null);

  const check = useCallback(async () => {
    setBusy("checking");
    setNote(null);
    try {
      setStatus(await request<UpdateStatus>("update-check", undefined, 70000));
    } catch (e) {
      setNote(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(null);
    }
  }, []);

  useEffect(() => void check(), [check]);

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
              ? "You have the newest version."
              : "Not checked yet.";

  return (
    <section>
      <h2 className="text-muted-foreground mb-1.5 px-1 text-[11px] font-medium tracking-wide uppercase">Updates</h2>
      <Card>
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
      </Card>
    </section>
  );
}
