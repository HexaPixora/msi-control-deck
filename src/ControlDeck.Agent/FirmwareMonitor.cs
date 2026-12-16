using ControlDeck.Core.Firmware;
using ControlDeck.Core.Models;
using ControlDeck.Windows.Control;
using ControlDeck.Windows.Firmware;

namespace ControlDeck.Agent;

/// <summary>
/// Polls the firmware (reads only) and keeps the latest state for the pipe
/// server. When the firmware cannot be reached, for example because the agent
/// is not elevated, it reports that and retries slowly.
/// </summary>
public sealed class FirmwareMonitor(ILogger<FirmwareMonitor> logger, AutoBoostStore autoBoost, KeptChoices kept, PutBackWindow putBack) : BackgroundService
{
    /// <summary>A gap this long between two samples means the laptop slept (or the agent was frozen).</summary>
    private static readonly TimeSpan ResumeGap = TimeSpan.FromSeconds(30);

    /// <summary>Until the first full read: settings without a record are recorded as found.</summary>
    private bool _adoptDue = true;

    /// <summary>
    /// Puts back the mode, charge limit, Cooler Boost and fan curve last chosen in Control Deck when the
    /// firmware no longer holds them: it forgets some at a restart, and MSI Center writes its own over
    /// them after every start and wake. <see cref="PutBackWindow"/> says when. Uses the same writes as
    /// the panel's buttons. Called with the channel held, right after a full read.
    /// </summary>
    private void Reapply(FirmwareReader reader, IFirmwareTransport transport, FirmwareState now)
    {
        if (_adoptDue)
        {
            _adoptDue = false;
            kept.AdoptMissing(now);
        }

        var at = DateTimeOffset.UtcNow;
        if (!putBack.IsOpen(at))
        {
            kept.NoteCoolerBoost(now.CoolerBoost);
            return;
        }

        var plan = putBack.Allow(kept.PlanReapply(now), now, at);
        if (plan.IsEmpty)
        {
            return;
        }

        var writer = new FirmwareWriter(transport, reader, new FirmwareWritePolicy());
        if (plan.Mode is { } mode)
        {
            var result = writer.SetPerformanceMode(mode);
            var power = result.Applied && plan.PairWindowsPowerMode ? WindowsPowerMode.Apply(mode) : null;
            logger.LogInformation(
                "Kept mode {Mode} put back: applied={Applied} {Message}{Power}",
                mode, result.Applied, result.Message, power is null ? "" : $" Windows power mode not set: {power}.");
            if (result.State is not null)
            {
                _latest = new FirmwareStatus(true, null, result.State, DateTimeOffset.Now);
            }
        }

        if (plan.ChargeLimit is { } percent)
        {
            var result = writer.SetChargeLimit(percent);
            logger.LogInformation("Kept charge limit {Percent}% put back: applied={Applied} {Message}", percent, result.Applied, result.Message);
            if (result.State is not null)
            {
                _latest = new FirmwareStatus(true, null, result.State, DateTimeOffset.Now);
            }
        }

        if (plan.CoolerBoost && !autoBoost.Current.Enabled)
        {
            var result = writer.SetCoolerBoost(true);
            logger.LogInformation("Kept Cooler Boost put back: applied={Applied} {Message}", result.Applied, result.Message);
            if (result.State is not null)
            {
                _latest = new FirmwareStatus(true, null, result.State, DateTimeOffset.Now);
            }
        }

        // Last, because a mode change may have reset it. A failed put-back keeps the choice for the next start or wake.
        if (plan.FanCurve is { } speeds)
        {
            _fanTable = null;
            var result = writer.SetFanCurve(speeds, kept.Current.KnownFanTables, _latest.State);
            logger.LogInformation("Kept fan curve {Speeds} checked: {Outcome} {Message}", FanCurve.Format(speeds), result.Outcome, result.Write.Message);
            if (result.Write.State is not null)
            {
                _latest = new FirmwareStatus(true, null, result.Write.State, DateTimeOffset.Now);
            }
        }
    }

    private readonly AutoBoostRule _autoBoostRule = new();

    public AutoBoostStatus AutoBoost => new(autoBoost.Current, _autoBoostRule.Active, _autoBoostRule.Paused);

    /// <summary>One step of the automatic Cooler Boost rule, on the sample just read.</summary>
    private void RunAutoBoost()
    {
        if (_latest.State is not { } state)
        {
            return;
        }

        var action = _autoBoostRule.Evaluate(
            autoBoost.Current, state.CpuTemperatureC, state.GpuTemperatureC, state.CoolerBoost, DateTimeOffset.Now);
        if (action == AutoBoostAction.None)
        {
            return;
        }

        var on = action == AutoBoostAction.TurnOn;
        var result = Write(
            $"Automatic Cooler Boost {(on ? "on" : "off")} at CPU {state.CpuTemperatureC} C, GPU {state.GpuTemperatureC} C",
            writer => writer.SetCoolerBoost(on));
        if (!result.Applied)
        {
            _autoBoostRule.WriteFailed(action);
        }
    }

    private static readonly TimeSpan SensorInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(60);
    private const int FullReadEvery = 6; // full state every 30 s, sensors in between

    private volatile FirmwareStatus _latest = new(false, "not read yet", null, null);

    // One firmware call at a time: the monitoring loop and writes share this gate.
    private readonly Lock _channel = new();
    private WmiFirmwareTransport? _transport;
    private FirmwareReader? _reader;

    public FirmwareStatus Latest => _latest;

    public FirmwareWriteResult SetCoolerBoost(bool on) =>
        Write($"Cooler Boost {(on ? "on" : "off")}", writer => writer.SetCoolerBoost(on));

    /// <summary>Sets the mode, then checks that the kept fan curve survived it.</summary>
    public FirmwareWriteResult SetPerformanceMode(PerformanceMode mode) =>
        Write($"Performance mode {mode}", writer => writer.SetPerformanceMode(mode, kept.Current));

    /// <summary>Read-only for the firmware: records the mode it holds now as the user's choice (chosen with MSI's own key).</summary>
    public FirmwareWriteResult KeepMode()
    {
        lock (_channel)
        {
            if (_reader is null)
            {
                return new FirmwareWriteResult(false, _latest.Error ?? "The firmware is not available.", null);
            }

            var state = _reader.ReadState();
            _latest = new FirmwareStatus(true, null, state, DateTimeOffset.Now);
            kept.RecordMode(state.PerformanceMode);
            logger.LogInformation("Mode {Mode} chosen with MSI's key is kept.", state.PerformanceMode);
            return new FirmwareWriteResult(true, "The mode is kept.", state);
        }
    }

    public FirmwareWriteResult SetChargeLimit(int percent) =>
        Write($"Charge limit {percent}%", writer => writer.SetChargeLimit(percent));

    /// <summary>Turns the custom fan curve on with these speeds, or goes back to automatic with null.</summary>
    public FanCurveResult SetFanCurve(IReadOnlyList<int>? speeds, IReadOnlyList<string> writtenByControlDeck)
    {
        // Nothing sent yet when the channel is closed, so the outcome starts as Unchanged.
        var outcome = FanCurveOutcome.Unchanged;
        var write = Write(
            speeds is null ? "Fan curve off" : $"Fan curve {FanCurve.Format(speeds)}",
            writer =>
            {
                var result = speeds is null ? writer.SetFanAutomatic() : writer.SetFanCurve(speeds, writtenByControlDeck);
                outcome = result.Outcome;
                return result.Write;
            });
        return new FanCurveResult(outcome, write);
    }

    // The table only changes when something writes it, so the panel's polling does not need a firmware call each time.
    private static readonly TimeSpan FanTableAge = TimeSpan.FromSeconds(30);
    private (FanTable Table, DateTimeOffset At)? _fanTable;

    /// <summary>Read-only: the fan table in the controller beside the curve kept on.</summary>
    public FanCurveStatus ReadFanCurve()
    {
        lock (_channel)
        {
            if (_reader is null || _latest.State is not { } state)
            {
                return FanCurveStatus.Missing(_latest.Error ?? "The firmware is not available.", kept.Current);
            }

            try
            {
                if (_fanTable is not { } cached || DateTimeOffset.Now - cached.At > FanTableAge)
                {
                    cached = (_reader.ReadFanTable(), DateTimeOffset.Now);
                    _fanTable = cached;
                }

                return FanCurveStatus.For(cached.Table, state.FanModeRaw, kept.Current);
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException)
            {
                logger.LogWarning("Fan curve not read: {Message}", ex.Message);
                return FanCurveStatus.Missing(ex.Message, kept.Current);
            }
        }
    }

    /// <summary>Lights or clears one mute light (bit 1 of 0x2C or 0x2D only).</summary>
    public FirmwareWriteResult SetMuteLight(MuteLight light, bool lit)
    {
        lock (_channel)
        {
            if (_transport is null || _reader is null || _latest.State is null)
            {
                return new FirmwareWriteResult(false, _latest.Error ?? "The firmware is not available.", null);
            }

            var result = new FirmwareWriter(_transport, _reader, new FirmwareWritePolicy()).SetMuteLight(light, lit, _latest.State);
            logger.LogInformation("{Light} light {On}: applied={Applied} {Message}", light, lit ? "on" : "off", result.Applied, result.Message);
            return result;
        }
    }

    /// <summary>Read-only: the keyboard light's level.</summary>
    public KeyboardLightReport ReadKeyboardLight()
    {
        lock (_channel)
        {
            if (_reader is null)
            {
                return new KeyboardLightReport(false, null, _latest.Error ?? "The firmware is not available.");
            }

            try
            {
                return _reader.ReadKeyboardLight() is { } raw && KeyboardLight.LevelOf(raw) is { } level
                    ? new KeyboardLightReport(true, level, null)
                    : new KeyboardLightReport(false, null, "The firmware does not report the keyboard light in a known form.");
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException)
            {
                logger.LogWarning("Keyboard light not read: {Message}", ex.Message);
                return new KeyboardLightReport(false, null, ex.Message);
            }
        }
    }

    /// <summary>Sets the keyboard light (0xD3 only).</summary>
    public FirmwareWriteResult SetKeyboardLight(int level)
    {
        lock (_channel)
        {
            if (_transport is null || _reader is null || _latest.State is null)
            {
                return new FirmwareWriteResult(false, _latest.Error ?? "The firmware is not available.", null);
            }

            var result = new FirmwareWriter(_transport, _reader, new FirmwareWritePolicy()).SetKeyboardLight(level, _latest.State);
            logger.LogInformation("Keyboard light {Level}: applied={Applied} {Message}", level, result.Applied, result.Message);
            return result;
        }
    }

    /// <summary>Read-only: Fn lock and MSI's flag (0xD9) and the two mute lights.</summary>
    public (KeyRegisters? Registers, string? Error) ReadKeyRegisters()
    {
        lock (_channel)
        {
            if (_reader is null)
            {
                return (null, _latest.Error ?? "The firmware is not available.");
            }

            try
            {
                return (_reader.ReadKeyRegisters(), null);
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException)
            {
                logger.LogWarning("Keyboard registers not read: {Message}", ex.Message);
                return (null, ex.Message);
            }
        }
    }

    /// <summary>Read-only. Returns the registers, or the reason they could not be read.</summary>
    public (GpuSwitchRegisters? Registers, string? Error) ReadGpuSwitchRegisters()
    {
        lock (_channel)
        {
            if (_reader is null)
            {
                return (null, _latest.Error ?? "The firmware is not available.");
            }

            try
            {
                return (_reader.ReadGpuSwitchRegisters(), null);
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException)
            {
                logger.LogWarning("GPU switch registers not read: {Message}", ex.Message);
                return (null, ex.Message);
            }
        }
    }

    /// <summary>Runs the whole graphics switch sequence while holding the firmware channel.</summary>
    public GpuSwitchResult SwitchGpu(GpuMode mode, IGpuSwitchVariable variable)
    {
        lock (_channel)
        {
            if (_transport is null || _reader is null || _latest.State is null)
            {
                return new GpuSwitchResult(false, false, _latest.Error ?? "The firmware is not available.");
            }

            var writer = new FirmwareWriter(_transport, _reader, new FirmwareWritePolicy());
            var result = new GpuSwitcher(variable, writer).Switch(mode, _latest.State);
            logger.LogInformation("Graphics mode {Mode}: applied={Applied} {Message}", mode, result.Applied, result.Message);
            return result;
        }
    }

    private FirmwareWriteResult Write(string what, Func<FirmwareWriter, FirmwareWriteResult> action)
    {
        lock (_channel)
        {
            if (_transport is null || _reader is null)
            {
                return new FirmwareWriteResult(false, _latest.Error ?? "The firmware is not available.", null);
            }

            _fanTable = null;
            var result = action(new FirmwareWriter(_transport, _reader, new FirmwareWritePolicy()));
            if (result.State is not null)
            {
                _latest = new FirmwareStatus(true, null, result.State, DateTimeOffset.Now);
            }

            logger.LogInformation("{What}: applied={Applied} {Message}", what, result.Applied, result.Message);
            return result;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var transport = new WmiFirmwareTransport();
                var reader = new FirmwareReader(transport);
                logger.LogInformation("Firmware channel opened.");

                lock (_channel)
                {
                    _transport = transport;
                    _reader = reader;
                }

                try
                {
                    putBack.Started(DateTimeOffset.UtcNow);
                    var lastSample = DateTimeOffset.UtcNow;
                    for (var tick = 0; !stoppingToken.IsCancellationRequested; tick++)
                    {
                        var sampleAt = DateTimeOffset.UtcNow;
                        if (sampleAt - lastSample > ResumeGap)
                        {
                            logger.LogInformation("Woke after {Gap}; checking the kept settings.", sampleAt - lastSample);
                            putBack.Woke(sampleAt);
                        }

                        lastSample = sampleAt;
                        lock (_channel)
                        {
                            if (tick % FullReadEvery == 0 || _latest.State is null || putBack.FirstCheckDue(sampleAt))
                            {
                                var state = reader.ReadState();
                                _latest = new FirmwareStatus(true, null, state, DateTimeOffset.Now);
                                Reapply(reader, transport, state);
                            }
                            else
                            {
                                var (cpu, gpu, rpm) = reader.ReadSensors();
                                _latest = new FirmwareStatus(
                                    true,
                                    null,
                                    _latest.State with { CpuTemperatureC = cpu, GpuTemperatureC = gpu, FanRpm = rpm },
                                    DateTimeOffset.Now);
                            }

                            RunAutoBoost();
                        }

                        await Task.Delay(SensorInterval, stoppingToken);
                    }
                }
                finally
                {
                    lock (_channel)
                    {
                        _transport = null;
                        _reader = null;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException or UnauthorizedAccessException)
            {
                logger.LogWarning("Firmware unavailable: {Message}", ex.Message);
                _latest = new FirmwareStatus(false, ex.Message, null, DateTimeOffset.Now);
                try
                {
                    await Task.Delay(RetryInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
