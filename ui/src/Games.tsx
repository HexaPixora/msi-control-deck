import { Trash2 } from "lucide-react";
import { useState } from "react";
import { Button, Input } from "@/components/ui";
import type { LagDetective } from "@/LagReport";
import { normalizeGame } from "@/lib/lag";
import { useNotify } from "@/lib/notify";

// Settings › Games: the one list of games. The lag detective records while one
// of them runs; Game Mode (its own branch) reads the same list and adds its
// controls to this group, under the list.

/** The closed group's one-line summary. */
export function gamesSummary(lag: LagDetective) {
  const games = lag.status?.games;
  if (!games) return lag.error ? "Cannot reach the agent" : "Loading…";
  if (games.length === 0) return "No games yet";
  return `${games.length} ${games.length === 1 ? "game" : "games"} · the lag detective records them`;
}

/**
 * The shared game list: the agent's lag-status games, saved with lag-games-set.
 * more goes under the Add field, in the same block: other ways to add a game.
 */
export function GamesList({ lag, more }: { lag: LagDetective; more?: React.ReactNode }) {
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
      <div className="text-muted-foreground border-b px-3 py-2.5 text-[11px]">
        When one of these runs, the lag detective records the session on its own and stops shortly after the game closes.
      </div>
      {games.map((game) => (
        <div key={game} className="flex items-center gap-3 border-b px-3 py-1.5">
          <span className="min-w-0 flex-1 truncate font-medium">{game}.exe</span>
          <Button
            aria-label={`Remove ${game}.exe`}
            title="Remove"
            className="text-muted-foreground hover:text-destructive size-7 shrink-0 px-0"
            disabled={!ready}
            onClick={() => void lag.setGames(games.filter((g) => g !== game), `${game}.exe removed from Games`)}
          >
            <Trash2 className="size-3.5" />
          </Button>
        </div>
      ))}
      <div className="space-y-2 px-3 py-2.5">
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
