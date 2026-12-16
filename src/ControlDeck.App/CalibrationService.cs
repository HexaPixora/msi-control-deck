using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using ControlDeck.App.Native;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Power;
using ControlDeck.Core.Storage;

namespace ControlDeck.App;

/// <summary>
/// Runs a battery calibration: reads the battery twice a minute, tells the user
/// when to unplug and when to plug in, and puts the charge limit back at the
/// end. What to do when is decided by <see cref="CalibrationRun"/>. It is saved
/// after each step, so it goes on after a restart. Without a calibration
/// nothing runs here. For use on the window's thread.
/// </summary>
internal sealed class CalibrationService
{
    // A test pair on another pipe keeps its own file.
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ControlDeck",
        $"calibration{(Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "")}.json");

    private readonly DeckSource _source;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private CalibrationMemory _memory;
    private bool _busy;

    public CalibrationService(DeckSource source)
    {
        _source = source;
        _memory = source.Keeps ? Read() : new CalibrationMemory();
        _timer.Tick += (_, _) => _ = StepAsync();
        if (HasWork)
        {
            _timer.Start();
        }
    }

    /// <summary>The run or its last result changed.</summary>
    public event Action? Changed;

    /// <summary>The user should do something, or it ended.</summary>
    public event Action<NoticeText>? Told;

    public CalibrationRun? Run => _memory.Run;

    public CalibrationResult? Last => _memory.Last;

    private bool HasWork => _memory.Run is not null || _memory.LimitBefore is not null;

    /// <summary>Returns what went wrong, or null.</summary>
    public async Task<string?> StartAsync()
    {
        if (Run is not null || _busy)
        {
            return null;
        }

        _busy = true;
        try
        {
            var (status, error) = await _source.AskAsync<StatusReport>(AgentProtocol.Status);
            if (status is null)
            {
                return error;
            }

            if (status.Battery is not { } battery || SmallFigures.Level(battery) is null)
            {
                return "Windows does not report this battery's level, so it cannot be calibrated.";
            }

            // A limit still waiting to be put back from the last time counts as the user's own.
            var limit = status.Firmware.State?.ChargeLimitPercent;
            var before = limit is < 100 ? limit : _memory.LimitBefore;
            if (limit is < 100 && await _source.RunAsync([new AgentStep(AgentProtocol.ChargeLimit, "100")]) is { } problem)
            {
                return problem;
            }

            var run = new CalibrationRun(CalibrationStep.Charge, DateTimeOffset.Now, battery.FullChargeCapacityWh, CalibrationRun.LowPercentFor(WindowsCriticalPercent()));
            Keep(new CalibrationMemory(run, before, _memory.Last));
            StayAwake(run.KeepsAwake(battery));
            Log("Battery calibration started.");
            return null;
        }
        finally
        {
            _busy = false;
        }
    }

    public async Task StopAsync()
    {
        if (Run is null)
        {
            return;
        }

        Log("Battery calibration stopped by the user.");
        Keep(_memory with { Run = null });
        await StepAsync();
    }

    private async Task StepAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            // No answer: the next reading tries again.
            if (await _source.AskAsync<StatusReport>(AgentProtocol.Status) is not { Data: { } status })
            {
                return;
            }

            var limit = status.Firmware.State?.ChargeLimitPercent;
            if (Run is { } run)
            {
                var (next, happened) = run.Next(status.Battery, limit, DateTimeOffset.Now);
                var result = happened == CalibrationEvent.Finished ? run.Result(status.Battery, DateTimeOffset.Now) : null;
                if (next != run)
                {
                    // A limit the user chose meanwhile is the one to keep.
                    Keep(new CalibrationMemory(next, happened == CalibrationEvent.LimitChanged ? null : _memory.LimitBefore, result ?? _memory.Last));
                }

                StayAwake(next is not null && status.Battery is { } battery && next.KeepsAwake(battery));
                if (CalibrationText.Notice(happened, run, result) is { } words)
                {
                    Log($"{words.Title}. {words.Text}");
                    Told?.Invoke(words);
                }
            }

            if (Run is null && _memory.LimitBefore is { } back && limit is not null)
            {
                // Another limit than 100% was chosen by hand in the meantime.
                var problem = limit < 100 ? null : await _source.RunAsync([new AgentStep(AgentProtocol.ChargeLimit, $"{back}")]);
                if (problem is null)
                {
                    Keep(_memory with { LimitBefore = null });
                }
                else
                {
                    Log($"The charge limit was not put back to {back}% yet: {problem}");
                }
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void Keep(CalibrationMemory memory)
    {
        _memory = memory;
        if (_source.Keeps)
        {
            try
            {
                SettingsFile.Write(FilePath, JsonSerializer.Serialize(memory, AgentProtocol.Json));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log($"The calibration could not be saved: {ex.Message}");
            }
        }

        if (HasWork)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        if (memory.Run is null)
        {
            StayAwake(false);
        }

        Changed?.Invoke();
    }

    private void Log(string line)
    {
        if (_source.Keeps)
        {
            PanelLog.Write(line);
        }
    }

    private static CalibrationMemory Read()
    {
        try
        {
            return JsonSerializer.Deserialize<CalibrationMemory>(File.ReadAllText(FilePath), AgentProtocol.Json) ?? new CalibrationMemory();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new CalibrationMemory(); // None yet, or a damaged file.
        }
    }

    /// <summary>The screen may still switch off; only sleep is held back.</summary>
    private void StayAwake(bool on)
    {
        if (_source.Keeps)
        {
            SetThreadExecutionState(on ? Continuous | SystemRequired : Continuous);
        }
    }

    /// <summary>The battery level at which Windows puts the laptop to sleep by itself.</summary>
    private static int? WindowsCriticalPercent()
    {
        if (PowerGetActiveScheme(0, out var scheme) != 0)
        {
            return null;
        }

        try
        {
            return PowerReadDCValueIndex(0, scheme, in BatteryGroup, in CriticalLevel, out var percent) == 0 && percent <= 100 ? (int)percent : null;
        }
        finally
        {
            LocalFree(scheme);
        }
    }

    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;

    private static readonly Guid BatteryGroup = new("e73a048d-bf27-4f12-9731-8b2076e8891f");
    private static readonly Guid CriticalLevel = new("9a66d8d7-4ff7-4ef9-b5a2-5a326ca2a469");

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(nint root, out nint scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(nint root, nint scheme, in Guid group, in Guid setting, out uint value);
}
