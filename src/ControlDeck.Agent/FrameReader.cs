using ControlDeck.Core.Ipc;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// Frames per second of the game the overlay is shown on. Counting runs only
/// while the tray app keeps asking, so it ends by itself when the overlay is
/// switched off, the game closes or the tray app is gone.
/// </summary>
public sealed class FrameReader(ILogger<FrameReader> logger) : IDisposable
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private Timer? _timer;
    private FrameMeter? _meter;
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
                _meter = new FrameMeter(pid, SessionName);
                (_pid, _started) = (pid, now);
                _timer ??= new Timer(_ => EndUnasked(), null, Lease, Lease);
                logger.LogInformation("Counting frames of process {Pid}{Problem}.", pid, _meter.Error is { } e ? $": {e}" : "");
            }

            return (_meter.Read(), _meter.Error);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            End();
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
