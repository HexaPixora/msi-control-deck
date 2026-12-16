namespace ControlDeck.Core.Performance;

/// <summary>Who told Windows about a frame. The first that tells any is believed.</summary>
public enum FrameSource
{
    /// <summary>Direct3D 10, 11 and 12.</summary>
    Dxgi,

    /// <summary>Direct3D 9.</summary>
    Direct3D9,

    /// <summary>Windows' graphics kernel, for games that use neither, such as Vulkan ones.</summary>
    Kernel,
}

/// <summary>
/// Frames per second from the time of each frame. Windows hands the frames over
/// in bundles, about one a second, so the rate comes from the frames' own times
/// and not from when they arrive. Safe to use from two threads.
/// </summary>
public sealed class FrameRate(long ticksPerSecond)
{
    /// <summary>A figure this old is no longer shown: the game stands still or shows no pictures.</summary>
    public const double KeepSeconds = 2.5;

    private readonly Lock _gate = new();
    private readonly Count[] _counts = new Count[Enum.GetValues<FrameSource>().Length];
    private double? _rate;
    private long _rateAt;

    private struct Count
    {
        /// <summary>The last frame of the bundle before, or the first frame ever; 0 before any.</summary>
        public long Before;
        public long Last;
        public int Frames;
    }

    public void Add(FrameSource source, long at)
    {
        lock (_gate)
        {
            ref var count = ref _counts[(int)source];
            if (count.Before == 0)
            {
                // Only its time is used: a rate needs the gap after it.
                count.Before = count.Last = at;
                return;
            }

            count.Frames++;
            count.Last = Math.Max(count.Last, at);
        }
    }

    /// <summary>The rate since the last call, or the one before while no new frames came; null when there is none.</summary>
    public double? Read(long now)
    {
        lock (_gate)
        {
            var found = false;
            for (var i = 0; i < _counts.Length; i++)
            {
                ref var count = ref _counts[i];
                if (count.Frames == 0)
                {
                    continue;
                }

                if (!found && count.Last > count.Before)
                {
                    found = true;
                    _rate = count.Frames * (double)ticksPerSecond / (count.Last - count.Before);
                    _rateAt = now;
                }

                (count.Before, count.Frames) = (count.Last, 0);
            }

            if (now - _rateAt > KeepSeconds * ticksPerSecond)
            {
                _rate = null;
            }

            return _rate;
        }
    }
}
