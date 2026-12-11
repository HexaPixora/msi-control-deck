namespace ControlDeck.Core.Firmware;

/// <summary>
/// The choices the agent puts back after the agent starts and after the laptop
/// wakes from sleep. MSI Center did this for its own saved mode; once it is
/// gone nothing else does. Only values the user picked in Control Deck are
/// kept, and only with the writes Control Deck already makes.
/// </summary>
/// <param name="Mode">"highest", "balanced" or "low-power", or null when never chosen.</param>
/// <param name="PairWindowsPowerMode">Whether the last mode choice also set the Windows power mode.</param>
/// <param name="ChargeLimit">100, 80 or 60, or null when never chosen.</param>
public sealed record KeptSettings(string? Mode, bool PairWindowsPowerMode, int? ChargeLimit)
{
    public static KeptSettings Empty { get; } = new(null, true, null);

    [System.Text.Json.Serialization.JsonIgnore]
    public PerformanceMode? KeptMode => Mode switch
    {
        "highest" => PerformanceMode.Highest,
        "balanced" => PerformanceMode.Middle,
        "low-power" => PerformanceMode.LowPower,
        _ => null,
    };

    public static string? ModeArg(PerformanceMode mode) => mode switch
    {
        PerformanceMode.Highest => "highest",
        PerformanceMode.Middle => "balanced",
        PerformanceMode.LowPower => "low-power",
        _ => null,
    };

    /// <summary>Drops anything that is not one of the values the agent's commands accept.</summary>
    public KeptSettings Cleaned() => new(
        KeptMode is null ? null : Mode,
        PairWindowsPowerMode,
        ChargeLimit is { } limit && FirmwareMap.ChargeLimitPercents.Contains(limit) ? limit : null);
}

/// <summary>What has to be written so the firmware holds the kept choices again.</summary>
public sealed record ReapplyPlan(PerformanceMode? Mode, bool PairWindowsPowerMode, int? ChargeLimit)
{
    public bool IsEmpty => Mode is null && ChargeLimit is null;

    /// <summary>Only what differs from the firmware right now: a value already in place is not written again.</summary>
    public static ReapplyPlan For(FirmwareState now, KeptSettings kept)
    {
        var clean = kept.Cleaned();
        var mode = clean.KeptMode is { } wanted && now.PerformanceMode != wanted ? wanted : (PerformanceMode?)null;
        var limit = clean.ChargeLimit is { } percent && now.ChargeLimitPercent != percent ? percent : (int?)null;
        return new ReapplyPlan(mode, clean.PairWindowsPowerMode, limit);
    }
}

/// <summary>Where the kept choices are stored (a file under ProgramData in the agent).</summary>
public interface IKeptSettingsFile
{
    KeptSettings Load();

    void Save(KeptSettings settings);
}

/// <summary>
/// The kept mode and charge limit, and the order of a change by hand against
/// the put-back after start and sleep. A change is recorded before it is
/// written: a put-back that runs between the write and the record (just after
/// waking, say) would otherwise see the new mode in the firmware, the old one
/// kept, and write the old one back over the user's choice. If the write does
/// not take, the earlier choice is restored, unless a newer change came in
/// meanwhile.
///
/// Every <c>performance-mode</c> command is a change by hand here, whoever
/// sends it: the panel, a profile, the power-source switch or Fn+F7. So the
/// put-back always uses the last of them.
/// </summary>
public sealed class KeptChoices(IKeptSettingsFile file)
{
    private readonly Lock _gate = new();
    private KeptSettings? _current;
    private long _version;

    public KeptSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current ??= file.Load().Cleaned();
            }
        }
    }

    /// <summary>What the put-back would write now, for the firmware as just read.</summary>
    public ReapplyPlan PlanReapply(FirmwareState now) => ReapplyPlan.For(now, Current);

    /// <summary>Records the mode, then runs the write.</summary>
    public FirmwareWriteResult ChangeMode(PerformanceMode mode, bool pairWindowsPowerMode, Func<FirmwareWriteResult> write) =>
        Change(kept => kept with { Mode = KeptSettings.ModeArg(mode), PairWindowsPowerMode = pairWindowsPowerMode }, write);

    /// <summary>Records the charge limit, then runs the write.</summary>
    public FirmwareWriteResult ChangeChargeLimit(int percent, Func<FirmwareWriteResult> write) =>
        Change(kept => kept with { ChargeLimit = percent }, write);

    private FirmwareWriteResult Change(Func<KeptSettings, KeptSettings> change, Func<FirmwareWriteResult> write)
    {
        KeptSettings before;
        long version;
        lock (_gate)
        {
            before = _current ??= file.Load().Cleaned();
            version = ++_version;
            Store(change(before).Cleaned());
        }

        var result = write();
        if (!result.Applied)
        {
            lock (_gate)
            {
                if (_version == version)
                {
                    Store(before);
                }
            }
        }

        return result;
    }

    private void Store(KeptSettings next)
    {
        if (next == _current)
        {
            return;
        }

        _current = next;
        file.Save(next);
    }
}
