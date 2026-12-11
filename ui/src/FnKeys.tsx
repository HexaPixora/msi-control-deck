import { RefreshCw } from "lucide-react";
import { useCallback, useEffect, useState } from "react";
import { Button, Switch } from "@/components/ui";
import { request } from "@/lib/bridge";
import type { FnKeySettings } from "@/lib/settings";
import type { FnKeyRegisters, FnKeyStatus } from "@/lib/types";

// Settings › Fn keys. The tray app handles the laptop's MSI keys in place of
// MSI's services: Fn+F5 mutes the microphone, Fn+F7 switches mode, and the
// camera, keyboard light, Fn lock, touchpad, Caps Lock and Num Lock get a popup.

const keyNames: Record<string, string> = {
  MicMute: "Microphone (Fn+F5)",
  Camera: "Camera (Fn+F6)",
  ModeKey: "Mode (Fn+F7)",
  KeyboardBacklight: "Keyboard light (Fn+F8)",
  FnLock: "Fn lock (Fn+Esc)",
  FnPressed: "Fn",
};

function Row({ title, hint, children }: { title: string; hint?: React.ReactNode; children: React.ReactNode }) {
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

/** The group's closed summary. */
export function fnKeysSummary(value: FnKeySettings) {
  if (!value.enabled) return "Off";
  return [value.popups ? "Popups" : "No popups", value.muteLights && "mute lights"].filter(Boolean).join(" · ");
}

/** The tray app's key listener, polled while the group is open. */
function useFnKeyStatus() {
  const [status, setStatus] = useState<FnKeyStatus | null>(null);
  useEffect(() => {
    let alive = true;
    const load = () =>
      request<FnKeyStatus | null>("fn-keys-status")
        .then((next) => alive && setStatus(next))
        .catch(() => alive && setStatus(null));
    void load();
    const timer = setInterval(() => void load(), 3000);
    return () => {
      alive = false;
      clearInterval(timer);
    };
  }, []);
  return status;
}

/** One read of the keyboard registers through the agent (0xD9, 0x2C, 0x2D). Reads only. */
function useKeyRegisters() {
  const [registers, setRegisters] = useState<FnKeyRegisters | null>(null);
  const [busy, setBusy] = useState(false);
  const read = useCallback(async () => {
    setBusy(true);
    try {
      setRegisters(await request<FnKeyRegisters>("fn-keys", undefined, 20000));
    } catch (e) {
      setRegisters({ available: false, error: e instanceof Error ? e.message : String(e) } as FnKeyRegisters);
    } finally {
      setBusy(false);
    }
  }, []);
  useEffect(() => {
    void read();
  }, [read]);
  return { registers, busy, read };
}

const onOff = (value: boolean | null | undefined) => (value == null ? "unknown" : value ? "on" : "off");

export function FnKeysSettingsBlock({ value, onChange }: { value: FnKeySettings; onChange: (value: FnKeySettings) => void }) {
  const status = useFnKeyStatus();
  const { registers, busy, read } = useKeyRegisters();
  const set = (patch: Partial<FnKeySettings>) => onChange({ ...value, ...patch });
  const msiRunning = status && (status.msiBroker || status.msiCenter);

  return (
    <>
      {status && !status.listening && <div className="text-warn border-b px-3 py-2 text-[11px]">{status.error ?? "The keyboard events are not being received."}</div>}
      {msiRunning && value.enabled && !value.evenWithMsi && (
        <div className="text-muted-foreground border-b px-3 py-2 text-[11px]">
          MSI's own key handler is running, so it keeps {status.msiBroker && status.msiCenter ? "the microphone and mode keys and its popups" : status.msiBroker ? "the microphone key and its popups" : "the mode key"}.
          Control Deck takes over once MSI's services are stopped.
        </div>
      )}

      <Row title="Handle Fn keys" hint="Fn+F5 mutes the microphone and Fn+F7 switches mode, as MSI Center did.">
        <Switch label="Handle Fn keys" checked={value.enabled} onChange={(enabled) => set({ enabled })} />
      </Row>
      <Row
        title="Show popups"
        hint={
          <>
            Microphone, camera, mode, keyboard light, Fn lock, touchpad, Caps Lock and Num Lock.{" "}
            <button className="text-brand hover:underline" onClick={() => void request("fn-keys-sample")}>
              Show a sample
            </button>
          </>
        }
      >
        <Switch label="Show popups" checked={value.popups} disabled={!value.enabled} onChange={(popups) => set({ popups })} />
      </Row>
      <Row
        title="Mute lights"
        hint={
          <>
            Keeps the lights on F1 and F5 in step with the speaker and microphone mute. Writes one bit in the firmware (bit 1 of 0x2D and 0x2C), as MSI's
            service did.
            {registers?.available && (
              <span className="block">
                Now: speaker light {onOff(registers.speakerLight)}, microphone light {onOff(registers.micLight)}.
              </span>
            )}
            {status?.lightsProblem && <span className="text-warn block">{status.lightsProblem}</span>}
          </>
        }
      >
        <Switch label="Mute lights" checked={value.muteLights} disabled={!value.enabled} onChange={(muteLights) => set({ muteLights })} />
      </Row>
      <Row title="Also while MSI runs" hint="Act even while MSI's own handler runs. Both then react to each key, so the microphone is muted and unmuted again.">
        <Switch label="Also while MSI runs" checked={value.evenWithMsi} disabled={!value.enabled} onChange={(evenWithMsi) => set({ evenWithMsi })} />
      </Row>

      <div className="text-muted-foreground flex items-center gap-2 px-3 py-2 text-[11px]">
        <div className="min-w-0 flex-1">
          {registers === null
            ? "Reading the keyboard registers…"
            : registers.available
              ? `Firmware: Fn lock ${onOff(registers.fnLock)}, MSI's software flag ${registers.msiFlag ? "set" : "clear"}.`
              : `Firmware not read: ${registers.error ?? "not available"}.`}
          {status?.lastKey && (
            <span className="block">
              Last key: {keyNames[status.lastKey] ?? status.lastKey}
              {status.lastKeyAt && `, ${new Date(status.lastKeyAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" })}`}.
            </span>
          )}
        </div>
        <Button aria-label="Read the keyboard registers again" title="Read again" className="size-7 shrink-0 px-0" disabled={busy} onClick={() => void read()}>
          <RefreshCw className={busy ? "size-3.5 animate-spin" : "size-3.5"} />
        </Button>
      </div>
    </>
  );
}
