namespace ControlDeck.Core.GameMode;

public enum GameWatchEvent
{
    None,
    Started,
    Ended,
}

/// <summary>
/// Turns repeated "which listed games are running" samples into one start and
/// one end. A session lasts while any listed game runs. The end waits for a
/// short grace period, so a game that restarts itself (or a launcher that hands
/// over to the game) does not set everything back and then up again.
/// </summary>
public sealed class GameWatch(TimeSpan endGrace)
{
    public static readonly TimeSpan DefaultEndGrace = TimeSpan.FromSeconds(10);

    private DateTimeOffset? _missingSince;

    /// <summary>The game the session is for (its executable path), or null when no session is open.</summary>
    public string? Active { get; private set; }

    /// <summary>Carries on a session left open by an earlier run, for example after the tray app restarted mid-game.</summary>
    public void Resume(string game)
    {
        Active = game;
        _missingSince = null;
    }

    /// <summary>Ends the session now, for example because Game Mode was switched off.</summary>
    public GameWatchEvent Stop()
    {
        if (Active is null)
        {
            return GameWatchEvent.None;
        }

        Active = null;
        _missingSince = null;
        return GameWatchEvent.Ended;
    }

    public GameWatchEvent Update(IReadOnlyCollection<string> runningGames, DateTimeOffset now)
    {
        if (Active is null)
        {
            if (runningGames.Count == 0)
            {
                return GameWatchEvent.None;
            }

            Active = runningGames.First();
            _missingSince = null;
            return GameWatchEvent.Started;
        }

        if (runningGames.Count > 0)
        {
            _missingSince = null;
            if (!runningGames.Contains(Active, StringComparer.OrdinalIgnoreCase))
            {
                // The first game closed while another listed one runs: the session goes on for that one.
                Active = runningGames.First();
            }

            return GameWatchEvent.None;
        }

        _missingSince ??= now;
        if (now - _missingSince < endGrace)
        {
            return GameWatchEvent.None;
        }

        return Stop();
    }
}
