using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ControlDeck.Core.Device;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// The drives' health and the laptop's details, in place of MSI Center's
/// System Info. Serial numbers stay hidden, and out of the copied text, until
/// the user shows them.
/// </summary>
internal sealed class LaptopGroup : SettingsGroup
{
    private readonly Poll _poll;
    private readonly Section _storage = new("\uEDA2", "Storage", flush: true);
    private readonly Section _details = new("\uE946", "Details", flush: true);
    private readonly CheckBox _serials;
    private readonly Button _copy;
    private DeviceInfoReport? _device;
    private IReadOnlyList<ScreenDetails> _screens = [];
    private StatusReport? _status;
    private string? _error;
    private string _service = "";
    private bool _answered;

    public LaptopGroup(NativeWindow deck)
        : base(deck)
    {
        _poll = new Poll(TimeSpan.FromSeconds(60), LoadAsync);
        _serials = Ui.Switch("Show serial numbers", on =>
        {
            _serials!.IsChecked = on;
            ShowDetails();
        });
        _copy = Ui.Button("Copy details", Copy, hint: "Copies the laptop's details as text, for a support request.", glyph: "\uE8C8");
        _copy.HorizontalAlignment = HorizontalAlignment.Right;
        Content = Ui.Stack(_storage, _details.Placed(top: 12));
        ShowStorage();
        ShowDetails();
    }

    public override void SetLive(bool live) => _poll.Run(live);

    public override void Show(StatusReport? status)
    {
        _status = status;
        var service = $"{status?.AgentVersion}|{status?.Firmware.State?.ControllerVersion}";
        if (service != _service)
        {
            _service = service;
            ShowDetails();
        }
    }

    private async Task LoadAsync()
    {
        var screens = Deck.Source.ScreensAsync();
        (_device, _error) = await Deck.Source.DeviceAsync();
        _screens = await screens;
        _answered = true;
        ShowStorage();
        ShowDetails();
    }

    private static string Unavailable(string problem, string older, string what) =>
        problem.Contains("unknown command", StringComparison.Ordinal) ? older : $"{what}: {problem}";

    private void ShowStorage()
    {
        var body = _storage.Body.Children;
        body.Clear();
        if (_device is { Drives.Count: > 0 } device)
        {
            foreach (var drive in device.Drives)
            {
                body.Add(Drive(drive));
            }

            return;
        }

        var problem = _error ?? _device?.DrivesError;
        body.Add(Ui.Block(Ui.Note(
            problem is not null ? Unavailable(problem, "Drive health needs the newer background service. Update Control Deck to see it.", "Drive health is unavailable")
            : _answered ? "Windows lists no internal drives."
            : "Reading the drives…")));
    }

    private static Tone ToneOf(DriveVerdict verdict) => verdict switch { DriveVerdict.Bad => Tone.Bad, DriveVerdict.Warn => Tone.Warn, _ => Tone.Normal };

    private static Border Drive(DriveReport drive)
    {
        var head = new DockPanel();
        var (label, tone) = drive.Verdict switch { DriveVerdict.Bad => ("Act now", Tone.Bad), DriveVerdict.Warn => ("Needs a look", Tone.Warn), _ => ("Healthy", Tone.Ok) };
        head.Children.Add(Ui.Badge(label, tone).Docked(Dock.Right).Placed(left: 12));
        var model = Ui.Title(drive.Model);
        model.ToolTip = drive.FirmwareVersion is { } version ? $"Firmware {version}" : null;
        head.Children.Add(Ui.Stack(model, Ui.Note($"{LaptopDetails.DriveSize(drive.SizeBytes)} {drive.Bus} {drive.Kind}{(drive.IsSystem ? " · Windows drive" : "")}")));
        var body = Ui.Stack(head);

        foreach (var warning in drive.Warnings)
        {
            var colour = ToneOf(warning.Level).Key("MutedText");
            var line = new DockPanel();
            var icon = Ui.Glyph(warning.Level == DriveVerdict.Bad ? "\uEA39" : "\uE7BA", 12, colour).Docked(Dock.Left).Placed(top: 2, right: 6);
            icon.VerticalAlignment = VerticalAlignment.Top;
            line.Children.Add(icon);
            line.Children.Add(Ui.Note(warning.Text, colour));
            body.Children.Add(line.Placed(top: 6));
        }

        var figures = SmallFigures.Drive(drive);
        if (figures.Count > 0)
        {
            var row = new UniformGrid { Rows = 1 };
            foreach (var figure in figures)
            {
                row.Children.Add(new Figure().Show(figure));
            }

            body.Children.Add(row.Placed(top: 8));
        }

        if (drive.Note is { } note)
        {
            body.Children.Add(Ui.Note(note).Placed(top: 4));
        }

        foreach (var volume in drive.Volumes)
        {
            var line = new DockPanel();
            var volumeTone = ToneOf(volume.Verdict);
            line.Children.Add(Ui.Note($"{PanelText.Bytes(volume.FreeBytes)} free of {PanelText.Bytes(volume.SizeBytes)}", volumeTone.Key("MutedText")).Docked(Dock.Right));
            line.Children.Add(Ui.Stressed(volume.Letter, volume.Label is { Length: > 0 } name ? "  " + name : ""));
            var bar = new ProgressBar { Value = volume.SizeBytes > 0 ? 100 - volume.FreePercent : 0 }.Named($"{volume.Letter} used").Placed(top: 4);
            bar.SetResourceReference(ForegroundProperty, volumeTone.Key("Primary"));
            body.Children.Add(Ui.Stack(line, bar).Placed(top: 10));
        }

        return Ui.Block(body);
    }

    private void ShowDetails()
    {
        var body = _details.Body.Children;
        body.Clear();
        var a = _device?.About;
        var firmware = _status?.Firmware.State;
        if (a is null)
        {
            var problem = _error ?? _device?.AboutError;
            body.Add(Ui.Block(Ui.Note(problem is null
                ? "Reading the laptop's details…"
                : Unavailable(problem, "The laptop's details need the newer background service.", "The laptop's details are unavailable")), 8));
        }
        else
        {
            Line("Laptop", a.Model ?? "Unknown model", LaptopDetails.Join(" · ", a.Manufacturer, a.Board is { } board ? $"board {board}" : null, a.Sku is { } sku ? $"SKU {sku}" : null));
            Line("BIOS", a.BiosVersion ?? "Not reported", LaptopDetails.Join(" · ", a.BiosDate, a.BiosVendor));
        }

        Line("EC firmware", (a?.ControllerVersion ?? firmware?.ControllerVersion ?? "Not available") + (firmware is { IsVerifiedController: false } ? " (unverified)" : ""));
        if (a?.Cpu is { } cpu)
        {
            Line("Processor", cpu.Name, $"{cpu.Cores} cores, {cpu.Threads} threads");
        }

        if (a?.Memory is { } memory)
        {
            Line("Memory", LaptopDetails.Memory(memory), [.. memory.Modules.Select(m => LaptopDetails.Join(" · ", m.Slot, PanelText.Bytes(m.SizeBytes), m.Maker, m.PartNumber))]);
        }

        foreach (var gpu in a?.Gpus ?? [])
        {
            Line("Graphics", gpu.Name, LaptopDetails.Join(" · ", $"Driver {LaptopDetails.Driver(gpu)}", gpu.DriverDate, gpu.MemoryBytes is { } bytes ? PanelText.Bytes(bytes) : null));
        }

        foreach (var screen in _screens)
        {
            Line("Display", LaptopDetails.Screen(screen), screen.Name);
        }

        if (a?.Windows is { } windows)
        {
            Line("Windows", LaptopDetails.Join(" ", windows.Edition, windows.Release), LaptopDetails.Join(" · ", $"Build {windows.Build}", windows.Architecture));
        }

        if (a?.BatteryDesignWh is { } design)
        {
            Line("Battery", $"{PanelText.Number(design, 1)} Wh design", a.BatteryFullWh is { } full ? $"Holds {PanelText.Number(full, 1)} Wh now" : null);
        }

        Line("Control Deck", $"App {Updates.Current}", $"Background service {_status?.AgentVersion ?? "offline"}");
        if (a is not null)
        {
            (_serials.Parent as DockPanel)?.Children.Remove(_serials);
            body.Add(new Row("Show serial numbers", "Hidden by default. When shown, Copy details includes them.", _serials));
            if (_serials.IsChecked == true)
            {
                Line("Serial number", a.Serials.System ?? "Not reported");
                Line("Board serial", a.Serials.Board ?? "Not reported");
            }
        }

        _copy.IsEnabled = _answered;
        if (_copy.Parent is Border before)
        {
            before.Child = null;
        }

        body.Add(Ui.Block(_copy));

        void Line(string label, string text, params string?[] below)
        {
            var row = new DockPanel();
            var name = Ui.Note(label).Docked(Dock.Left).Placed(top: 1);
            name.Width = 132;
            row.Children.Add(name);
            var lines = Ui.Stack(new TextBox { Text = text }.Styled("CopyText").Named(label));
            foreach (var more in below.Where(b => !string.IsNullOrEmpty(b)))
            {
                lines.Children.Add(Ui.Note(more!));
            }

            row.Children.Add(lines);
            body.Add(Ui.Block(row, 8));
        }
    }

    private void Copy()
    {
        var serials = _serials.IsChecked == true;
        try
        {
            Clipboard.SetText(LaptopDetails.Text(_device, _screens, Updates.Current, serials));
            Deck.Notify(serials ? "Details copied, with serial numbers." : "Details copied, without serial numbers.", warn: false);
        }
        catch (ExternalException)
        {
            // Another program is holding the clipboard.
            Deck.Notify("The details could not be copied.", warn: true);
        }
    }
}
