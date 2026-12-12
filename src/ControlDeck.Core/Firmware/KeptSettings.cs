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
/// <param name="FanCurve">The custom fan curve as "38,40,45,54,60,68", or null while the fan is on automatic.</param>
/// <param name="FanTables">
/// The last few fan tables Control Deck wrote, newest first, separated by ";".
/// They tell its own curve in the controller from another program's.
/// </param>
/// <param name="CoolerBoost">True while Cooler Boost is switched on by hand (cooling "Max"). The temperature rule keeps its own file.</param>
public sealed record KeptSettings(
    string? Mode, bool PairWindowsPowerMode, int? ChargeLimit, string? FanCurve = null, string? FanTables = null, bool CoolerBoost = false)
{
    private const int FanTablesKept = 4;

    public static KeptSettings Empty { get; } = new(null, true, null);

    /// <summary>The six speeds of the kept curve, or null when the fan is on automatic.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int[]? FanSpeeds => Firmware.FanCurve.Parse(FanCurve);

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> KnownFanTables =>
        (FanTables ?? "").Split(';').Where(table => Firmware.FanCurve.Parse(table) is not null).ToArray();

    /// <summary>Turns the curve on (noting its table as Control Deck's own) or off with null.</summary>
    public KeptSettings WithFanCurve(string? curve) => curve is null
        ? this with { FanCurve = null }
        : this with { FanCurve = curve, FanTables = string.Join(';', KnownFanTables.Prepend(curve).Distinct().Take(FanTablesKept)) };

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
        ChargeLimit is { } limit && FirmwareMap.ChargeLimitPercents.Contains(limit) ? limit : null,
        FanSpeeds is null ? null : FanCurve,
        KnownFanTables is { Count: > 0 } tables ? string.Join(';', tables.Take(FanTablesKept)) : null,
        CoolerBoost);
}

/// <summary>
/// What has to be written so the firmware holds the kept choices again, in this
/// order: mode, charge limit, Cooler Boost, fan curve. The curve comes last
/// because a mode change may reset it.
/// </summary>
/// <param name="FanCurve">
/// The kept curve, whenever one is on: whether it is still in place takes a
/// read of the fan table, and <see cref="FirmwareWriter.SetFanCurve"/> writes
/// nothing if it is.
/// </param>
/// <param name="CoolerBoost">True when it has to be switched on again. It is never switched off here.</param>
public sealed record ReapplyPlan(
    PerformanceMode? Mode, bool PairWindowsPowerMode, int? ChargeLimit, IReadOnlyList<int>? FanCurve = null, bool CoolerBoost = false)
{
    public static ReapplyPlan Nothing { get; } = new(null, false, null);

    public bool IsEmpty => Mode is null && ChargeLimit is null && FanCurve is null && !CoolerBoost;

    /// <summary>Only what differs from the firmware right now: a value already in place is not written again.</summary>
    public static ReapplyPlan For(FirmwareState now, KeptSettings kept)
    {
        var clean = kept.Cleaned();
        var mode = clean.KeptMode is { } wanted && now.PerformanceMode != wanted ? wanted : (PerformanceMode?)null;
        var limit = clean.ChargeLimit is { } percent && now.ChargeLimitPercent != percent ? percent : (int?)null;
        return new ReapplyPlan(mode, clean.PairWindowsPowerMode, limit, clean.FanSpeeds, clean.CoolerBoost && !now.CoolerBoost);
    }
}

/// <summary>Where the kept choices are stored (a file under ProgramData in the agent).</summary>
public interface IKeptSettingsFile
{
    KeptSettings Load();

    void Save(KeptSettings settings);
}

/// <summary>
/// The kept mode, charge limit and fan curve, and the order of a change by hand against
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

    // One count per setting: a failed mode change must not undo a fan curve chosen meanwhile.
    private long _modeVersion;
    private long _chargeVersion;
    private long _fanVersion;
    private long _boostVersion;
    private int _boostOffReads;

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

    /// <summary>
    /// Called once when the agent starts. A mode or charge limit with no record
    /// (chosen before the agent kept them, as after the update from 0.9.0) is
    /// recorded as the laptop holds it now, so the next restart does not lose it.
    /// The Windows power mode is left alone: nobody asked for a pairing here.
    /// </summary>
    public void AdoptMissing(FirmwareState now)
    {
        if (!now.IsVerifiedController)
        {
            return;
        }

        lock (_gate)
        {
            var next = _current ??= file.Load().Cleaned();
            if (next.Mode is null && KeptSettings.ModeArg(now.PerformanceMode) is { } mode)
            {
                next = next with { Mode = mode, PairWindowsPowerMode = false };
            }

            if (next.ChargeLimit is null)
            {
                next = next with { ChargeLimit = now.ChargeLimitPercent };
            }

            Store(next.Cleaned());
        }
    }

    /// <summary>Records a mode chosen with MSI's own key, which is already in the firmware.</summary>
    public void RecordMode(PerformanceMode mode)
    {
        if (KeptSettings.ModeArg(mode) is not { } arg)
        {
            return;
        }

        lock (_gate)
        {
            _modeVersion++;
            Store((_current ??= file.Load().Cleaned()) with { Mode = arg });
        }
    }

    /// <summary>Records Cooler Boost switched by hand, then runs the write.</summary>
    public FirmwareWriteResult ChangeCoolerBoost(bool on, Func<FirmwareWriteResult> write) =>
        Change(
            ref _boostVersion,
            kept => kept with { CoolerBoost = on },
            (now, before) => now with { CoolerBoost = before.CoolerBoost },
            write);

    /// <summary>The temperature rule took over, so Cooler Boost is no longer on by hand.</summary>
    public void ForgetCoolerBoost()
    {
        lock (_gate)
        {
            _boostVersion++;
            Store((_current ??= file.Load().Cleaned()) with { CoolerBoost = false });
        }
    }

    /// <summary>
    /// Called with each full read outside the put-back window. Something else
    /// switched Cooler Boost off (MSI's key or app): loud fans must not come
    /// back by themselves later. Two reads in a row, because a change by hand
    /// is recorded just before it is written.
    /// </summary>
    public void NoteCoolerBoost(bool on)
    {
        lock (_gate)
        {
            _boostOffReads = on || !(_current ??= file.Load().Cleaned()).CoolerBoost ? 0 : _boostOffReads + 1;
            if (_boostOffReads >= 2)
            {
                _boostOffReads = 0;
                Store(_current! with { CoolerBoost = false });
            }
        }
    }

    /// <summary>Records the mode, then runs the write.</summary>
    public FirmwareWriteResult ChangeMode(PerformanceMode mode, bool pairWindowsPowerMode, Func<FirmwareWriteResult> write) =>
        Change(
            ref _modeVersion,
            kept => kept with { Mode = KeptSettings.ModeArg(mode), PairWindowsPowerMode = pairWindowsPowerMode },
            (now, before) => now with { Mode = before.Mode, PairWindowsPowerMode = before.PairWindowsPowerMode },
            write);

    /// <summary>Records the charge limit, then runs the write.</summary>
    public FirmwareWriteResult ChangeChargeLimit(int percent, Func<FirmwareWriteResult> write) =>
        Change(
            ref _chargeVersion,
            kept => kept with { ChargeLimit = percent },
            (now, before) => now with { ChargeLimit = before.ChargeLimit },
            write);

    /// <summary>
    /// Records the fan curve (null for automatic), then runs the write, which
    /// gets the tables Control Deck wrote before this one. After a failure the
    /// record follows the fan: refused before any write, the earlier curve
    /// still runs and stays kept; rolled back, the fan is on automatic and no
    /// curve is kept. Once turned off, a curve is never put back, even if the
    /// controller did not confirm it.
    /// </summary>
    public FanCurveResult ChangeFanCurve(IReadOnlyList<int>? speeds, Func<IReadOnlyList<string>, FanCurveResult> write)
    {
        KeptSettings before;
        long version;
        lock (_gate)
        {
            before = _current ??= file.Load().Cleaned();
            version = ++_fanVersion;
            Store(before.WithFanCurve(speeds is null ? null : FanCurve.Format(speeds)).Cleaned());
        }

        FanCurveResult? result = null;
        try
        {
            result = write(before.KnownFanTables);
            return result;
        }
        finally
        {
            if (speeds is not null && result?.Outcome != FanCurveOutcome.CurveOn)
            {
                // No result means a read before the first write failed: nothing was written either.
                var untouched = result is null or { Outcome: FanCurveOutcome.Unchanged };
                lock (_gate)
                {
                    if (_fanVersion == version)
                    {
                        Store(untouched
                            ? _current! with { FanCurve = before.FanCurve, FanTables = before.FanTables }
                            : _current! with { FanCurve = null });
                    }
                }
            }
        }
    }

    private FirmwareWriteResult Change(
        ref long count,
        Func<KeptSettings, KeptSettings> change,
        Func<KeptSettings, KeptSettings, KeptSettings> undo,
        Func<FirmwareWriteResult> write)
    {
        KeptSettings before;
        long version;
        lock (_gate)
        {
            before = _current ??= file.Load().Cleaned();
            version = ++count;
            Store(change(before).Cleaned());
        }

        var result = write();
        if (!result.Applied)
        {
            lock (_gate)
            {
                if (count == version)
                {
                    Store(undo(_current!, before));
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
