import { FolderOpen, Gamepad2, Plus, Trash2 } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { Button, Switch } from "@/components/ui";
import { gamesSummary } from "@/Games";
import type { LagDetective } from "@/LagReport";
import { request } from "@/lib/bridge";
import { normalizeGame } from "@/lib/lag";
import { useNotify } from "@/lib/notify";
import { builtInProfiles, describe, type Profile } from "@/lib/profiles";
import type { GameModeSettings } from "@/lib/settings";
import type { AppInfo, GameModeStatus } from "@/lib/types";
import { cn } from "@/lib/utils";

// Game Mode: when a game from the list starts, the tray app applies the gaming
// profile, switches Cooler Boost on and runs the chosen prep steps; when the
// game ends it puts the earlier profile and Cooler Boost setting back. The games
// are the shared list in Settings › Games (GamesList); this block sits under it.

const maxGames = 40;
const maxCloseApps = 16;

/**
 * Polls Game Mode's state from the tray app. Each start and end is shown once
 * as a change message; one that happened before the panel was opened is not.
 */
export function useGameModeStatus() {
  const [status, setStatus] = useState<GameModeStatus | null>(null);
  const seen = useRef<number | null>(null);
  const notify = useNotify();

  useEffect(() => {
    let alive = true;
    const load = async () => {
      try {
        const next = await request<GameModeStatus | null>("game-mode-status");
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

/** Game Mode's badge in the row under the status strip, beside the recording badge. Opens Settings › Games. */
export function GameModeBadge({ status, onOpen }: { status: GameModeStatus | null | undefined; onOpen: () => void }) {
  if (!status?.active) return null;
  return (
    <button
      onClick={onOpen}
      title={[`Game Mode is on for ${status.game}. Open its settings.`, ...status.notes].join("\n")}
      className="border-ok/30 bg-ok/10 text-ok hover:bg-ok/15 inline-flex h-[22px] max-w-full min-w-0 items-center gap-1.5 rounded-md border px-2 text-[11px] font-medium transition-colors"
    >
      <Gamepad2 className="size-3 shrink-0" aria-hidden />
      <span className="truncate">Game Mode on: {status.game}</span>
    </button>
  );
}

/** The Games group's closed summary: the shared list's, plus whether Game Mode is on. */
export function gamesGroupSummary(lag: LagDetective, value: GameModeSettings) {
  if (!value.enabled) return gamesSummary(lag);
  const games = lag.status?.games;
  if (!games) return "Game Mode on";
  if (games.length === 0) return "No games yet · Game Mode on";
  return `${games.length} ${games.length === 1 ? "game" : "games"} · Game Mode on`;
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

const exeName = (path: string) => path.split("\\").pop() ?? path;

/** A list of running apps (with a readable path) to pick one from. */
function RunningPicker({
  skip,
  onPick,
  onClose,
  className,
}: {
  skip: (app: AppInfo) => boolean;
  onPick: (app: AppInfo) => void;
  onClose: () => void;
  className?: string;
}) {
  const [apps, setApps] = useState<AppInfo[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    request<AppInfo[]>("apps")
      .then(setApps)
      .catch((e) => setError(e instanceof Error ? e.message : String(e)));
  }, []);

  const choices = (apps ?? []).filter((a) => !a.isProtected && a.exePath && !skip(a));

  return (
    <div className={cn("bg-muted/40 enter", className ?? "border-b")}>
      <div className="flex items-center gap-2 pt-1.5 pr-1.5 pl-3 text-[11px]">
        <span className="text-muted-foreground flex-1">Running apps</span>
        <button className="text-muted-foreground hover:text-foreground hover:bg-accent rounded-md px-1.5 py-0.5 font-medium" onClick={onClose}>
          Done
        </button>
      </div>
      <ul className="max-h-40 overflow-y-auto py-1">
        {error && <li className="text-warn px-3 py-1 text-[11px]">{error}</li>}
        {!apps && !error && <li className="text-muted-foreground px-3 py-1 text-[11px]">Loading…</li>}
        {apps && choices.length === 0 && <li className="text-muted-foreground px-3 py-1 text-[11px]">Nothing else to add.</li>}
        {choices.map((app) => (
          <li key={app.key}>
            <button className="focus-inset hover:bg-accent/60 flex w-full items-center gap-2 px-3 py-1.5 text-left" onClick={() => onPick(app)}>
              <Plus className="text-muted-foreground size-3 shrink-0" />
              <span className="truncate">{app.name}</span>
              <span className="text-muted-foreground ml-auto truncate pl-2 text-[11px]">{exeName(app.exePath!)}</span>
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}

function ListItem({ title, detail, onRemove }: { title: string; detail?: string; onRemove: () => void }) {
  return (
    <div className="flex items-center gap-3 border-b px-3 py-1.5">
      <div className="min-w-0 flex-1">
        <div className="truncate font-medium">{title}</div>
        {detail && (
          <div className="text-muted-foreground truncate text-[11px]" title={detail}>
            {detail}
          </div>
        )}
      </div>
      <Button aria-label={`Remove ${title}`} title="Remove" className="text-muted-foreground hover:text-destructive size-7 shrink-0 px-0" onClick={onRemove}>
        <Trash2 className="size-3.5" />
      </Button>
    </div>
  );
}

/** A small heading inside the Games group. */
function SubHeading({ children, className }: { children: React.ReactNode; className?: string }) {
  return <div className={cn("text-muted-foreground border-b px-3 pt-3 pb-1 text-[11px] font-medium tracking-wide uppercase", className)}>{children}</div>;
}

/**
 * Under the shared list's Add field: add a game that is running, or browse to its .exe.
 * With the full path, Game Mode can set the RTX GPU before the game's first launch.
 */
export function GamePickers({ lag }: { lag: LagDetective }) {
  const notify = useNotify();
  const [picking, setPicking] = useState(false);
  const games = lag.status?.games ?? [];
  const ready = lag.status !== null && !lag.busy;

  const addGame = async (path: string) => {
    const name = normalizeGame(exeName(path));
    if (games.includes(name)) return notify(`${name}.exe is already on the list`, "warn");
    if (games.length >= maxGames) return notify(`The list holds up to ${maxGames} games`, "warn");
    await lag.setGames([...games, name], `${name}.exe added to Games`);
    await request("game-gpu-prefer", path).catch((e) => notify(e instanceof Error ? e.message : String(e), "warn"));
  };

  const browse = async () => {
    try {
      const picked = await request<{ path: string; name: string } | null>("pick-exe", undefined, 10 * 60 * 1000);
      if (picked) await addGame(picked.path);
    } catch (e) {
      notify(e instanceof Error ? e.message : String(e), "warn");
    }
  };

  return (
    <>
      <div className="flex flex-wrap items-center gap-1.5">
        <span className="text-muted-foreground mr-0.5 text-[11px]">Or add</span>
        <Button variant="outline" className="h-7 px-2.5" aria-expanded={picking} disabled={!ready} title="Pick a game that is running now" onClick={() => setPicking(!picking)}>
          <Plus className="size-3.5" /> Running app
        </Button>
        <Button variant="outline" className="h-7 px-2.5" disabled={!ready} title="Find the game's .exe" onClick={() => void browse()}>
          <FolderOpen className="size-3.5" /> Browse…
        </Button>
      </div>
      {picking && (
        <RunningPicker
          className="rounded-md border"
          skip={(app) => games.includes(normalizeGame(exeName(app.exePath!)))}
          onPick={(app) => void addGame(app.exePath!)}
          onClose={() => setPicking(false)}
        />
      )}
    </>
  );
}

/** Game Mode's controls in Settings › Games, under the shared game list. */
export function GameModeSettingsBlock({
  value,
  profiles,
  onChange,
  lag,
}: {
  value: GameModeSettings;
  profiles: Profile[];
  onChange: (gameMode: GameModeSettings) => void;
  lag: LagDetective;
}) {
  const [picking, setPicking] = useState(false);
  const set = (patch: Partial<GameModeSettings>) => onChange({ ...value, ...patch });
  const allProfiles = [...builtInProfiles, ...profiles];
  const profile = allProfiles.find((p) => p.id === value.profileId) ?? builtInProfiles[0];
  const games = lag.status?.games ?? [];

  return (
    <>
      <SubHeading className="border-t">Game Mode</SubHeading>
      <Row title="Turn on" hint="When a game on the list starts, get the laptop ready for it. When it ends, put everything back.">
        <Switch label="Game Mode" checked={value.enabled} onChange={(enabled) => set({ enabled })} />
      </Row>

      <div className={cn(!value.enabled && "opacity-60")}>
        <Row title="Gaming profile" hint={describe(profile)}>
          <select
            aria-label="Gaming profile"
            value={profile.id}
            onChange={(e) => set({ profileId: e.target.value })}
            className="border-input dark:bg-input/30 h-7 max-w-36 rounded-md border bg-transparent px-2 text-xs outline-none"
          >
            {allProfiles.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </Row>
        <Row title="Cooler Boost at once" hint="Fans to full as soon as the game starts, instead of waiting for the temperature.">
          <Switch label="Cooler Boost at once" checked={value.boostAtStart} onChange={(boostAtStart) => set({ boostAtStart })} />
        </Row>
        <Row title="Run games on the RTX GPU" hint="Sets Windows graphics preference High performance for each game Game Mode sees.">
          <Switch label="Run games on the RTX GPU" checked={value.preferDiscreteGpu} onChange={(preferDiscreteGpu) => set({ preferDiscreteGpu })} />
        </Row>

        <SubHeading>Game prep</SubHeading>
        <Row title="Shut down WSL and Docker" hint="Runs wsl --shutdown. Frees the memory Linux and Docker hold; unsaved work there is lost.">
          <Switch label="Shut down WSL and Docker" checked={value.shutDownWsl} onChange={(shutDownWsl) => set({ shutDownWsl })} />
        </Row>
        <Row title="Free RAM" hint="After the other steps, the same as Free RAM on Home.">
          <Switch label="Free RAM before playing" checked={value.freeMemory} onChange={(freeMemory) => set({ freeMemory })} />
        </Row>
        <div className="border-b px-3 pt-2.5 pb-1.5">
          <div className="font-medium">Close these apps</div>
          <div className="text-muted-foreground mt-0.5 text-[11px]">Asked to close the same way as the stop button. An app waiting to save is left open.</div>
        </div>
        {value.closeApps.map((app) => (
          <ListItem key={app.key} title={app.name} detail={app.key} onRemove={() => set({ closeApps: value.closeApps.filter((a) => a !== app) })} />
        ))}
        {picking && (
          <RunningPicker
            skip={(app) => value.closeApps.some((a) => a.key.toLowerCase() === app.key.toLowerCase()) || games.includes(normalizeGame(exeName(app.exePath!)))}
            onPick={(app) => value.closeApps.length < maxCloseApps && set({ closeApps: [...value.closeApps, { key: app.key, name: app.name }] })}
            onClose={() => setPicking(false)}
          />
        )}
        <div className="px-3 py-2.5">
          <Button variant="outline" className="h-7 px-2.5" aria-expanded={picking} disabled={value.closeApps.length >= maxCloseApps} onClick={() => setPicking(!picking)}>
            <Plus className="size-3.5" /> Running app
          </Button>
        </div>
      </div>
    </>
  );
}
