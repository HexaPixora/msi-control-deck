namespace ControlDeck.Core.Firmware;

/// <summary>When to turn Cooler Boost on and off by itself. Temperatures in degrees Celsius.</summary>
public sealed record AutoBoostSettings(bool Enabled, int OnAtC, int OffBelowC)
{
    public const int MinOnAtC = 70;
    public const int MaxOnAtC = 95;
    public const int MinOffBelowC = 50;
    public const int MinGapC = 5;

    public static AutoBoostSettings Default { get; } = new(false, 88, 75);

    /// <summary>Null when usable, otherwise what is wrong.</summary>
    public string? Problem()
    {
        if (OnAtC is < MinOnAtC or > MaxOnAtC)
        {
            return $"The turn-on temperature must be between {MinOnAtC} and {MaxOnAtC} °C.";
        }

        if (OffBelowC < MinOffBelowC || OffBelowC > OnAtC - MinGapC)
        {
            return $"The turn-off temperature must be between {MinOffBelowC} °C and {MinGapC} °C below the turn-on temperature.";
        }

        return null;
    }
}

public sealed record AutoBoostStatus(AutoBoostSettings Settings, bool Active, bool Paused);

public enum AutoBoostAction
{
    None,
    TurnOn,
    TurnOff,
}

/// <summary>
/// Decides, one temperature sample at a time, whether Cooler Boost should be
/// switched. It only ever turns off a boost it turned on itself, so a boost
/// the user switched on by hand is left alone. If the user switches off a
/// boost the rule turned on, the rule pauses until the laptop has cooled down.
/// </summary>
public sealed class AutoBoostRule
{
    /// <summary>Hot samples in a row before turning on, so a one-sample spike does nothing.</summary>
    public const int HotSamplesNeeded = 2;

    /// <summary>The average over this long must be under the lower temperature before turning off.</summary>
    public static readonly TimeSpan CoolFor = TimeSpan.FromSeconds(60);

    private int _hotSamples;
    private DateTimeOffset? _coolSince;
    private readonly List<(DateTimeOffset At, int Hottest)> _recent = [];

    /// <summary>True while Cooler Boost is on because this rule turned it on.</summary>
    public bool Active { get; private set; }

    /// <summary>True after the user overrode the rule; cleared once the laptop is cool again.</summary>
    public bool Paused { get; private set; }

    public AutoBoostAction Evaluate(AutoBoostSettings settings, int cpuC, int gpuC, bool boostOn, DateTimeOffset now)
    {
        if (!settings.Enabled)
        {
            var release = Active && boostOn;
            Reset();
            return release ? AutoBoostAction.TurnOff : AutoBoostAction.None;
        }

        var hottest = Math.Max(cpuC, gpuC);
        if (hottest is <= 0 or > 125)
        {
            return AutoBoostAction.None; // not a believable reading
        }

        if (Active && !boostOn)
        {
            // Someone switched it off while the rule had it on.
            Active = false;
            Paused = true;
            _coolSince = null;
        }

        if (Paused)
        {
            if (hottest < settings.OffBelowC)
            {
                Paused = false;
            }

            _hotSamples = 0;
            return AutoBoostAction.None;
        }

        if (!boostOn)
        {
            _hotSamples = hottest >= settings.OnAtC ? _hotSamples + 1 : 0;
            if (_hotSamples < HotSamplesNeeded)
            {
                return AutoBoostAction.None;
            }

            _hotSamples = 0;
            _coolSince = null;
            _recent.Clear();
            Active = true;
            return AutoBoostAction.TurnOn;
        }

        if (!Active)
        {
            return AutoBoostAction.None; // switched on by hand: not ours to switch off
        }

        // Judge the last minute as a whole. CPU readings jump by 10 °C for a single
        // sample even when the laptop is cool (seen on the machine: 73, 73, 84, 73),
        // so waiting for an unbroken minute under the line would never finish.
        _coolSince ??= now;
        _recent.Add((now, hottest));
        _recent.RemoveAll(sample => now - sample.At > CoolFor);

        if (hottest >= settings.OnAtC)
        {
            // Properly hot again: start the minute over.
            _coolSince = now;
            _recent.Clear();
            return AutoBoostAction.None;
        }

        if (now - _coolSince < CoolFor || _recent.Average(sample => sample.Hottest) >= settings.OffBelowC)
        {
            return AutoBoostAction.None;
        }

        Active = false;
        _coolSince = null;
        _recent.Clear();
        return AutoBoostAction.TurnOff;
    }

    /// <summary>Call when a switch the rule asked for did not happen.</summary>
    public void WriteFailed(AutoBoostAction action)
    {
        if (action == AutoBoostAction.TurnOn)
        {
            Active = false;
        }
        else if (action == AutoBoostAction.TurnOff)
        {
            Active = true;
        }
    }

    private void Reset()
    {
        Active = false;
        Paused = false;
        _hotSamples = 0;
        _coolSince = null;
        _recent.Clear();
    }
}
