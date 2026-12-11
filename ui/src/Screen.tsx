import { Moon } from "lucide-react";
import { useEffect, useState } from "react";
import { Button, Segmented } from "@/components/ui";
import { request } from "@/lib/bridge";
import { useNotify } from "@/lib/notify";
import type { ScreenColour } from "@/lib/settings";

// Settings › Screen: the built-in screen's colours. MSI True Color does not support
// this laptop's panel, so Warm follows the Anti-Blue tint in MSI's helper program
// instead: a gamma ramp the tray app sets on the built-in screen only. Default puts the
// screen's own colours back, and so does quitting Control Deck.

interface ScreenColourStatus {
  mode: ScreenColour;
  available: boolean;
  message: string | null;
}

const names: Record<ScreenColour, string> = { default: "Default", warm: "Warm" };

/** The closed group's one-line summary. */
export function screenSummary(value: ScreenColour) {
  return value === "warm" ? "Warm colours on the built-in screen" : "Default colours";
}

export function ScreenColourBlock({ value, onChange }: { value: ScreenColour; onChange: (value: ScreenColour) => void }) {
  const notify = useNotify();
  const [status, setStatus] = useState<ScreenColourStatus | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    request<ScreenColourStatus>("screen-colour-status")
      .then(setStatus)
      .catch(() => setStatus(null));
  }, []);

  const choose = async (mode: ScreenColour) => {
    setBusy(true);
    try {
      const next = await request<ScreenColourStatus>("screen-colour-set", mode);
      setStatus(next);
      onChange(mode);
      notify(mode === "warm" ? "Screen colour: Warm. Pick Default to undo." : "Screen colour: Default");
    } catch (e) {
      notify(e instanceof Error ? e.message : String(e), "warn");
    } finally {
      setBusy(false);
    }
  };

  const current = status?.mode ?? value;
  const note = status?.message;

  return (
    <>
      <div className="space-y-2 border-b px-3 py-2.5">
        <div className="flex items-center gap-3">
          <div className="min-w-0 flex-1">
            <div className="font-medium">Screen colour</div>
            <div className="text-muted-foreground mt-0.5 text-[11px]">Warm cuts blue light on the built-in screen. Default puts its own colours back.</div>
          </div>
          <div className="w-36 shrink-0">
            <Segmented
              label="Screen colour"
              value={current}
              disabled={busy || status?.available === false}
              onChange={(mode) => void choose(mode)}
              options={[
                { value: "default", label: names.default, hint: "The screen's own colours" },
                { value: "warm", label: names.warm, hint: "Less blue, like MSI's Anti-Blue" },
              ]}
            />
          </div>
        </div>
        {note && <div className="text-warn text-[11px]">{note}</div>}
      </div>
      <div className="flex items-center gap-3 px-3 py-2.5">
        <div className="text-muted-foreground min-w-0 flex-1 text-[11px]">
          For a schedule or a stronger tint, use Windows Night light. Turn Warm off while Night light is on.
        </div>
        <Button variant="outline" className="shrink-0" onClick={() => void request("open-night-light").catch(() => notify("Night light settings did not open", "warn"))}>
          <Moon className="size-3.5" />
          Night light
        </Button>
      </div>
    </>
  );
}
