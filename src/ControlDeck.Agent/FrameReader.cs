using System.Diagnostics;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Performance;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// Frames per second of the game in front, for the overlay and the history of
/// games. Counting runs only while the tray app keeps asking, so it ends by
/// itself when both are switched off, the game closes or the tray app is gone.
/// </summary>
public sealed class FrameReader(ILogger<FrameReader> logger) : IDisposable
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private Timer? _timer;
    private FrameMeter? _meter;
    private FrameBook? _book;
    private string? _game;
    private int _pid;
    private DateTimeOffset _started;
    private DateTimeOffset _asked;

    /// <summary>A name per pipe, so a test agent does not end the counting of the installed one.</summary>
    private static string SessionName => $"{AgentProtocol.PipeName}.Frames";

    public (double? Fps, string? Error) Read(int pid)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            _asked = now;
            if (_meter is null || _pid != pid || (_meter.Error is not null && now - _started > RetryAfter))
            {
                _meter?.Dispose();
                if (_pid != pid || _book is null)
                {
                    // Kept while the user is away from the game for a while.
                    (_book, _game) = (new FrameBook(Stopwatch.Frequency), NameOf(pid));
                }

                _meter = new FrameMeter(pid, SessionName, _book);
                (_pid, _started) = (pid, now);
                _timer ??= new Timer(_ => EndUnasked(), null, Lease, Lease);
                logger.LogInformation("Counting frames of process {Pid}{Problem}.", pid, _meter.Error is { } e ? $": {e}" : "");
            }

            _book!.InFront(Stopwatch.GetTimestamp());
            return (_meter.Read(), _meter.Error);
        }
    }

    /// <summary>The frames this game showed in front since the last call; null when none were counted.</summary>
    public FrameTally? Take(string game)
    {
        lock (_gate)
        {
            return _game == game ? _book?.Take() : null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            End();
        }
    }

    private static string? NameOf(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return GameList.Normalize(process.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private void EndUnasked()
    {
        lock (_gate)
        {
            if (_meter is not null && DateTimeOffset.UtcNow - _asked >= Lease)
            {
                End();
                logger.LogInformation("Counting frames ended.");
            }
        }
    }

    private void End()
    {
        _timer?.Dispose();
        _meter?.Dispose();
        (_timer, _meter) = (null, null);
    }
}
