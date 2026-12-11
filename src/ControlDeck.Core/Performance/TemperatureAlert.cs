namespace ControlDeck.Core.Performance;

/// <summary>
/// Decides when to warn that the CPU has been too hot for a while: the
/// temperature must stay above the limit for <see cref="HoldFor"/>, and after a
/// warning the next one waits at least <see cref="Cooldown"/>. A missing
/// reading or a gap longer than <see cref="MaxGap"/> (sleep, agent restart)
/// starts the hold again, so a stale reading never fires it.
/// </summary>
public sealed class TemperatureAlert
{
    public static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(30);

    public const int DefaultLimitC = 95;
    public const int MinLimitC = 70;
    public const int MaxLimitC = 100;

    private DateTimeOffset? _aboveSince;
    private DateTimeOffset? _lastReading;
    private DateTimeOffset? _lastAlert;
    private int _limitC = DefaultLimitC;

    /// <summary>Clamps a limit from the settings file into the allowed range.</summary>
    public static int ClampLimit(int? limitC) => Math.Clamp(limitC ?? DefaultLimitC, MinLimitC, MaxLimitC);

    /// <summary>
    /// Feeds one reading. Returns true when a warning is due now. A changed
    /// limit starts the hold again; the cooldown still applies.
    /// </summary>
    public bool Add(double? cpuTemperatureC, int limitC, DateTimeOffset at)
    {
        limitC = ClampLimit(limitC);
        if (limitC != _limitC || cpuTemperatureC is null || (_lastReading is { } last && at - last > MaxGap))
        {
            _aboveSince = null;
        }

        _limitC = limitC;
        _lastReading = at;

        if (cpuTemperatureC is not { } celsius || celsius <= limitC)
        {
            _aboveSince = null;
            return false;
        }

        _aboveSince ??= at;
        if (at - _aboveSince < HoldFor || (_lastAlert is { } previous && at - previous < Cooldown))
        {
            return false;
        }

        _lastAlert = at;
        return true;
    }

    /// <summary>Forgets the hold, for example when the alert is switched off. The cooldown is kept.</summary>
    public void Reset()
    {
        _aboveSince = null;
        _lastReading = null;
    }
}
