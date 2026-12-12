namespace ControlDeck.Core.Firmware;

/// <summary>
/// Decides when the kept choices are checked and put back. Once is not enough:
/// while MSI Center is installed its service writes its own mode and charge
/// limit at every start, after the agent has already run. Its own log on the
/// laptop shows the mode 13 to 52 seconds after MSI's service starts, the
/// charge limit 35 to 109 seconds after, and the mode again within about 8
/// seconds of every wake.
///
/// So a start or a sign-in opens a window. The first check puts everything
/// back; after that each setting is put back once more at most. MSI writes
/// once per start, so a second change is somebody's choice (Fn+F7 while MSI
/// still handles it, for example) and is left alone. A wake gets one check,
/// late enough to come after MSI's write.
/// </summary>
public sealed class PutBackWindow
{
    public static readonly TimeSpan StartLength = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan WakeDelay = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private bool _firstPending;
    private DateTimeOffset _firstAt;
    private DateTimeOffset _until;
    private bool _modeLeft;
    private bool _chargeLeft;
    private bool _boostLeft;
    private bool _fanLeft;

    /// <summary>The agent started, the firmware channel opened, or somebody signed in.</summary>
    public void Started(DateTimeOffset now) => Open(now, now + StartLength);

    public void Woke(DateTimeOffset now) => Open(now + WakeDelay, now);

    /// <summary>True when the first check is due, so the caller makes a full read now.</summary>
    public bool FirstCheckDue(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _firstPending && now >= _firstAt;
        }
    }

    /// <summary>True while a check is still to come or later changes are still put back.</summary>
    public bool IsOpen(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _firstPending || now < _until;
        }
    }

    /// <summary>The part of <paramref name="plan"/> to write now, for the full read <paramref name="state"/> it was made from.</summary>
    public ReapplyPlan Allow(ReapplyPlan plan, FirmwareState state, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_firstPending && now >= _firstAt)
            {
                _firstPending = false;
                return plan;
            }

            if (now >= _until)
            {
                return ReapplyPlan.Nothing;
            }

            // The curve is in every plan while one is kept; it only needs a look when the mode or the fan mode moved.
            var fanMoved = plan.Mode is not null || state.FanModeRaw != FirmwareMap.FanFollowsCurve;
            var allowed = plan with
            {
                Mode = _modeLeft ? plan.Mode : null,
                ChargeLimit = _chargeLeft ? plan.ChargeLimit : null,
                CoolerBoost = _boostLeft && plan.CoolerBoost,
                FanCurve = _fanLeft && fanMoved ? plan.FanCurve : null,
            };
            _modeLeft &= allowed.Mode is null;
            _chargeLeft &= allowed.ChargeLimit is null;
            _boostLeft &= !allowed.CoolerBoost;
            _fanLeft &= allowed.FanCurve is null;
            return allowed;
        }
    }

    private void Open(DateTimeOffset firstAt, DateTimeOffset until)
    {
        lock (_gate)
        {
            _firstPending = true;
            _firstAt = firstAt;
            _until = until > _until ? until : _until;
            _modeLeft = _chargeLeft = _boostLeft = _fanLeft = true;
        }
    }
}
