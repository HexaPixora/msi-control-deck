namespace ControlDeck.Core.Performance;

/// <summary>
/// How long frames took, as counts in fixed steps of time: small enough to keep
/// for a whole evening, and exact enough to tell how the slowest ones did.
/// </summary>
public sealed class FrameTally
{
    /// <summary>A longer gap is not a slow frame: the game was loading, paused or not in front.</summary>
    public const double LongestSeconds = 2;

    // A quarter of a millisecond each up to 100 ms (10 FPS), then five milliseconds each.
    private const double FineSeconds = 0.00025, CoarseSeconds = 0.005, FineEnd = 0.1;
    private const int FineSteps = 400, Steps = FineSteps + 381;

    private readonly int[] _frames = new int[Steps];
    private readonly double[] _seconds = new double[Steps];

    public long Frames { get; private set; }

    public double Seconds { get; private set; }

    public bool IsEmpty => Frames == 0;

    /// <summary>The average over every frame, or null without frames.</summary>
    public double? Fps => Seconds > 0 ? Frames / Seconds : null;

    /// <summary>
    /// The worst moments: the average of the slowest one in a hundred frames,
    /// as game tests give it. Null with too few frames to say.
    /// </summary>
    public double? LowFps
    {
        get
        {
            var wanted = Frames / 100;
            if (wanted == 0)
            {
                return null;
            }

            var (left, seconds) = (wanted, 0d);
            for (var i = Steps - 1; i >= 0 && left > 0; i--)
            {
                if (_frames[i] > 0)
                {
                    var taken = Math.Min(left, _frames[i]);
                    seconds += _seconds[i] * taken / _frames[i];
                    left -= taken;
                }
            }

            return wanted / seconds;
        }
    }

    /// <param name="seconds">From the frame before to this one.</param>
    public void Add(double seconds)
    {
        if (seconds is not (> 0 and <= LongestSeconds))
        {
            return;
        }

        var step = seconds < FineEnd ? (int)(seconds / FineSeconds) : FineSteps + (int)((seconds - FineEnd) / CoarseSeconds);
        _frames[step]++;
        _seconds[step] += seconds;
        Frames++;
        Seconds += seconds;
    }

    public void Add(FrameTally? other)
    {
        if (other is null or { IsEmpty: true })
        {
            return;
        }

        for (var i = 0; i < Steps; i++)
        {
            _frames[i] += other._frames[i];
            _seconds[i] += other._seconds[i];
        }

        Frames += other.Frames;
        Seconds += other.Seconds;
    }

    public void Clear()
    {
        if (!IsEmpty)
        {
            Array.Clear(_frames);
            Array.Clear(_seconds);
            (Frames, Seconds) = (0, 0);
        }
    }
}

/// <summary>
/// The frames of a game while it is in front. The tray app asks about once or
/// twice in two seconds for as long as it is; frames shown after the last time
/// it asked are dropped, because games slow down behind other windows. Safe to
/// use from several threads.
/// </summary>
public sealed class FrameBook(long ticksPerSecond)
{
    /// <summary>Asked again later than this, the game was not in front in between.</summary>
    public const double FrontSeconds = 4.5;

    private readonly Lock _gate = new();
    private FrameTally _kept = new();
    private FrameTally _open = new();
    private FrameSource? _source;
    private long _last;
    private long? _asked;

    /// <summary>One frame, with the time Windows gave it.</summary>
    public void Add(FrameSource source, long at)
    {
        lock (_gate)
        {
            if (_source is null || source < _source)
            {
                // The first in the list that tells of frames is believed, as in FrameRate.
                _open.Clear();
                (_source, _last) = (source, at);
                return;
            }

            if (source == _source && at > _last)
            {
                _open.Add((double)(at - _last) / ticksPerSecond);
                _last = at;
            }
        }
    }

    /// <summary>The game is in front now.</summary>
    public void InFront(long now)
    {
        lock (_gate)
        {
            if (_asked is { } before && now - before <= FrontSeconds * ticksPerSecond)
            {
                _kept.Add(_open);
            }

            _open.Clear();
            _asked = now;
        }
    }

    /// <summary>The frames kept since the last call, or null when there were none.</summary>
    public FrameTally? Take()
    {
        lock (_gate)
        {
            if (_kept.IsEmpty)
            {
                return null;
            }

            var taken = _kept;
            _kept = new FrameTally();
            return taken;
        }
    }
}
