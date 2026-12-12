import { useEffect, useState } from "react";
import { request } from "./bridge";
import type { GameInfo } from "./types";

// The title and logo of each listed game, found by the tray app from the game's
// own .exe. The list itself holds plain file names.

const known = new Map<string, GameInfo>();

/** "Red Dead Redemption 2" when it is known, else the plain name. */
export function gameTitle(game: string): string {
  return known.get(game.toLowerCase())?.title ?? game;
}

export const gameInfo = (game: string): GameInfo | undefined => known.get(game.toLowerCase());

/** Looks the games up when the list changes, and when one starts: a running game shows where it is. Held by the app, so a new answer redraws every page that names a game. */
export function useGameInfo(games: string[] | undefined, playing: boolean) {
  const [, setVersion] = useState(0);
  const key = JSON.stringify(games ?? []);
  useEffect(() => {
    if (key === "[]") return;
    let alive = true;
    request<GameInfo[]>("game-info", key)
      .then((found) => {
        for (const game of found ?? []) known.set(game.exe, game);
        if (alive) setVersion((v) => v + 1);
      })
      .catch(() => {
        // The list keeps the file names.
      });
    return () => {
      alive = false;
    };
  }, [key, playing]);
}
