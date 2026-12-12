import { Gamepad2, ListChecks, Trash2 } from "lucide-react";
import { useState } from "react";
import { IconOrLetter } from "@/AppIcon";
import { GameModeSettingsBlock, GamePickers } from "@/GameMode";
import { Button, Input, Section, Switch } from "@/components/ui";
import type { LagDetective } from "@/LagReport";
import { gameInfo, gameTitle } from "@/lib/games";
import { normalizeGame } from "@/lib/lag";
import { useNotify } from "@/lib/notify";
import type { Settings } from "@/lib/settings";

// The Games page: the one list of games. The lag detective records while one of
// them runs, and Game Mode gets the laptop ready for them.

/**
 * The shared game list: the agent's lag-status games, saved with lag-games-set.
 * more goes under the Add field, in the same block: other ways to add a game.
 */
function GamesList({ lag, more }: { lag: LagDetective; more?: React.ReactNode }) {
  const notify = useNotify();
  const [draft, setDraft] = useState("");
  const games = lag.status?.games ?? [];
  const ready = lag.status !== null && !lag.busy;

  const add = () => {
    const name = normalizeGame(draft);
    if (!name) return;
    if (games.includes(name)) return notify(`${name}.exe is already on the list`, "warn");
    setDraft("");
    void lag.setGames([...games, name], `${name}.exe added to Games`);
  };

  return (
    <>
      <div className="text-muted-foreground border-y px-4 py-2.5 text-xs">
        When one of these runs, the lag detective records the session on its own and stops shortly after the game closes.
      </div>
      {games.map((game) => (
        <div key={game} className="flex items-center gap-3 border-b px-4 py-2">
          <IconOrLetter src={gameInfo(game)?.icon ?? null} name={gameTitle(game)} className="size-9" />
          <div className="min-w-0 flex-1" title={gameInfo(game)?.path ?? undefined}>
            <div className="truncate font-medium">{gameTitle(game)}</div>
            <div className="text-muted-foreground truncate text-xs">
              {game}.exe{gameInfo(game) && !gameInfo(game)?.path && " · title and logo appear after its next start"}
            </div>
          </div>
          <Button
            aria-label={`Remove ${gameTitle(game)}`}
            title="Remove"
            className="text-muted-foreground hover:text-destructive size-7 shrink-0 px-0"
            disabled={!ready}
            onClick={() => void lag.setGames(games.filter((g) => g !== game), `${gameTitle(game)} removed from Games`)}
          >
            <Trash2 className="size-3.5" />
          </Button>
        </div>
      ))}
      {lag.status && games.length === 0 && <div className="text-muted-foreground border-b px-4 py-6 text-center">No games yet. Add a running one, or browse to its .exe.</div>}
      <div className="space-y-2 px-4 py-2.5">
        <form
          className="flex gap-1.5"
          onSubmit={(e) => {
            e.preventDefault();
            add();
          }}
        >
          <Input aria-label="Game program name" placeholder="game.exe" value={draft} onChange={(e) => setDraft(e.target.value)} />
          <Button type="submit" variant="outline" disabled={!draft.trim() || !ready}>
            Add
          </Button>
        </form>
        {more}
      </div>
    </>
  );
}

export function GamesView({ lag, settings, onSettings }: { lag: LagDetective; settings: Settings; onSettings: (patch: Partial<Settings>) => void }) {
  const mode = settings.gameMode;
  const games = lag.status?.games;
  const count = games ? `${games.length} ${games.length === 1 ? "game" : "games"}` : lag.error ? "Cannot reach the background service" : "Loading…";
  return (
    <div className="grid grid-cols-2 items-start gap-3">
      <Section icon={<ListChecks />} title="Your games" aside={count} flush>
        <GamesList lag={lag} more={<GamePickers lag={lag} />} />
      </Section>
      <Section
        icon={<Gamepad2 />}
        title="Game Mode"
        aside={<Switch label="Game Mode" checked={mode.enabled} onChange={(enabled) => onSettings({ gameMode: { ...mode, enabled } })} />}
        flush
      >
        <GameModeSettingsBlock value={mode} profiles={settings.profiles} onChange={(gameMode) => onSettings({ gameMode })} lag={lag} />
      </Section>
    </div>
  );
}
