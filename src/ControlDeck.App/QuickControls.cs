using ControlDeck.App.Native;
using ControlDeck.Core.FnKeys;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App;

/// <summary>
/// Changes made without the window, from the tray menu and with shortcuts. The
/// same commands as the window's buttons, worked out from settings read just
/// before. One change runs at a time; of those asked for meanwhile the last one
/// follows. A popup says what was set, like the mode key's.
/// </summary>
/// <param name="show">Shows a popup; true shows it even when the user switched popups off.</param>
internal sealed class QuickControls(DeckSource source, Action<FnPopup, bool> show)
{
    private sealed record Change(IReadOnlyList<AgentStep> Steps, FnPopup Popup);

    private Func<Task>? _next;
    private string? _coolingBefore;
    private bool _busy;

    /// <summary>The settings last read; null until they were.</summary>
    public StatusReport? Status { get; private set; }

    /// <summary>Why the service gave no answer last time, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>New settings were read.</summary>
    public event Action? Read;

    /// <summary>Something was changed from here.</summary>
    public event Action? Changed;

    public PanelSettings Settings => source.Settings();

    public async Task ReadAsync()
    {
        var (status, problem) = await source.AskAsync<StatusReport>(AgentProtocol.Status);
        Status = status ?? Status;
        Problem = problem;
        if (status is not null && PanelChoices.CurrentCooling(status) is { } cooling and not "max")
        {
            _coolingBefore = cooling;
        }

        Read?.Invoke();
    }

    public void SetProfile(string id) => Run(status =>
        Settings is var settings && settings.Profiles.FirstOrDefault(p => p.Id == id) is { } profile
            ? new Change(PanelChoices.SetProfile(profile, status, settings.PairWindowsPowerMode), FnPopups.Profile(profile.Name))
            : null);

    public void SetMode(string mode) => Run(status =>
        new Change(PanelChoices.SetMode(mode, status, Settings.PairWindowsPowerMode), FnPopups.Mode(GameModePlanner.ModeFromArg(mode))));

    public void SetCooling(string cooling) => Run(status => Cool(status, cooling));

    /// <summary>Cooler Boost on, or back to the cooling that was set before it.</summary>
    public void ToggleFullFan() => Run(status => Cool(status, PanelChoices.ToggleFullFan(PanelChoices.CurrentCooling(status), _coolingBefore)));

    public void Do(ShortcutAction action)
    {
        if (action.ProfileId is { } profile)
        {
            SetProfile(profile);
        }
        else if (action.Id == ShortcutAction.FullFan)
        {
            ToggleFullFan();
        }
    }

    private static Change Cool(StatusReport status, string cooling) => new(PanelChoices.SetCooling(cooling, status), FnPopups.Cooling(cooling));

    /// <summary>Trims process memory and clears the standby list, as the button on Home does.</summary>
    public void FreeMemory() => Queue(async () =>
    {
        var (result, problem) = await source.AskAsync<FreeMemoryResult>(AgentProtocol.FreeMemory, seconds: 30);
        if (result is { Freed: true })
        {
            show(FnPopups.Memory(result.FreedBytes), false);
            return;
        }

        PanelLog.Write($"Free RAM from the tray failed: {result?.Message ?? problem}");
        show(FnPopups.Problem("RAM not freed"), true);
    });

    private void Run(Func<StatusReport, Change?> plan) => Queue(() => ApplyAsync(plan));

    private async void Queue(Func<Task> work)
    {
        _next = work;
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            while (_next is { } now)
            {
                _next = null;
                await now();
            }

            await ReadAsync();
            Changed?.Invoke();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ApplyAsync(Func<StatusReport, Change?> plan)
    {
        await ReadAsync();
        if (Problem is not null || Status is not { Firmware.State: not null } status)
        {
            PanelLog.Write($"Quick change not made: {Problem ?? Status?.Firmware.Error ?? "the firmware was not read"}");
            show(FnPopups.Problem("Laptop not reachable"), true);
            return;
        }

        if (plan(status) is not { } change)
        {
            return;
        }

        show(change.Popup, false);
        if (await source.RunAsync(change.Steps) is { } problem)
        {
            PanelLog.Write($"Quick change to {change.Popup.Title} failed: {problem}");
            show(FnPopups.Problem($"{change.Popup.Title} not set"), true);
        }
    }
}
