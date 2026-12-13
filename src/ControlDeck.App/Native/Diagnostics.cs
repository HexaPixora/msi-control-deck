using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>
/// The lag detective, folded: records why games slow down and shows a short
/// report. The agent does the recording, so it keeps going while the window is closed.
/// </summary>
internal sealed class LagCard : Border
{
    private readonly LagDetective _lag;
    private readonly Fold _fold = new("\uE9D9", "Lag detective");
    private readonly TextBlock _hint = Ui.Note();
    private readonly Button _record;
    private readonly Border _problems;
    private readonly TextBlock _problem = Ui.Note(colour: "Warn");
    private readonly StackPanel _report = Ui.Stack();
    private readonly TextBlock _games = Ui.Note();
    private LagReport? _shown;

    public LagCard(NativeWindow deck)
    {
        _lag = deck.Lag;
        _record = Ui.Button("Record", () => _ = _lag.Status is { Recording: true } ? _lag.StopAsync() : _lag.StartAsync()).Placed(left: 12);
        _record.Height = 28;
        var top = new DockPanel();
        top.Children.Add(_record.Docked(Dock.Right));
        _hint.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_hint);
        _problems = Ui.Block(_problem, 8);

        var link = new TextBlock { Text = "Games", FontSize = 12, FontWeight = FontWeights.Medium };
        link.Colour("Brand");
        var content = new DockPanel();
        content.Children.Add(Ui.Line(link, Ui.Glyph("\uE76C", 9, "Brand").Placed(left: 4)).Docked(Dock.Right).Placed(left: 12));
        content.Children.Add(_games);
        var open = new Button { Content = content, Tag = new CornerRadius(0, 0, 13, 13), Padding = new Thickness(16, 8, 16, 8) }.Styled("StripButton").Named("Open Games");
        open.Click += (_, _) => deck.Open("games");
        var strip = Ui.Block(open);
        strip.Padding = default;

        _fold.Body.Children.Add(Ui.Block(top));
        _fold.Body.Children.Add(_problems);
        _fold.Body.Children.Add(_report);
        _fold.Body.Children.Add(strip);
        _fold.Opened += Redraw;
        Child = _fold;
        _lag.Changed += Redraw;
        _lag.Ticked += ShowSummary;
        Redraw();
    }

    public void Open() => _fold.IsOpen = true;

    private void Redraw()
    {
        ShowSummary();
        if (!_fold.IsOpen)
        {
            return;
        }

        var status = _lag.Status;
        var recording = status is { Recording: true };
        _hint.Text = LagText.Hint(status, _lag.TitleOf);
        _record.ShowIf(status is not null);
        _record.IsEnabled = !_lag.IsBusy;
        _record.Content = recording ? "Stop" : "Record";
        _record.Named(recording ? "Stop recording" : "Record");
        string?[] problems =
        [
            status?.GpuError is { } gpu ? $"Graphics card readings are missing: {gpu}." : null,
            _lag.Error is { } error ? $"Cannot reach the agent: {error}" : null,
        ];
        _problem.Text = string.Join(Environment.NewLine, problems.OfType<string>());
        _problems.ShowIf(_problem.Text.Length > 0);
        _games.Text = LagText.AutoRecords(_lag.Games, _lag.TitleOf);

        var report = recording ? status!.Current : status?.LastReport;
        if (!ReferenceEquals(report, _shown) || report is null)
        {
            _shown = report;
            _report.Children.Clear();
            if (report is not null)
            {
                ShowReport(report, recording);
            }
        }
    }

    private void ShowSummary()
    {
        if (_lag.Status is not { } status)
        {
            _fold.Say(_lag.Error is null ? "Loading…" : "Cannot reach the agent");
        }
        else if (status.Recording)
        {
            var what = status is { Mode: "auto", Game: { } game } ? _lag.TitleOf(game) : "until you stop it";
            _fold.Say($"Recording {LagText.Clock(_lag.Elapsed)} · {what}", Tone.Bad);
        }
        else
        {
            _fold.Say(LagText.Summary(status, _lag.TitleOf));
        }
    }

    private void ShowReport(LagReport report, bool live)
    {
        var started = report.StartedAt.LocalDateTime;
        var when = live ? "" : $" · {started:MMM d} {started:HH:mm}";
        var head = new DockPanel();
        var badge = report.Findings.Count == 0
            ? Ui.Badge("No slowdown found", Tone.Ok)
            : Ui.Badge($"{report.Findings.Count} {(report.Findings.Count == 1 ? "cause" : "causes")}", Severity(report.Findings[0]));
        head.Children.Add(badge.Docked(Dock.Right).Placed(left: 8));
        head.Children.Add(Ui.Stack(
            Ui.Title(live ? "So far" : report.Game is { } game ? _lag.TitleOf(game) : "Last session"),
            Ui.Note(LagText.Duration(report.TotalSeconds) + when + (report.Trimmed ? " · last 2 hours only" : ""))));
        _report.Children.Add(Ui.Block(head));

        var shares = Ui.Stack();
        if (report.Cpu.Available)
        {
            shares.Children.Add(Share("CPU hot or held back", report.Cpu.ThrottledShare, Max(report.Cpu.MaxTemperatureC)));
        }

        if (report.Gpu.Available)
        {
            shares.Children.Add(Share("GPU capped while busy", report.Gpu.CappedShare,
                LaptopDetails.Join(", ", Max(report.Gpu.MaxTemperatureC), report.Gpu.AveragePowerW is { } watts ? $"{PanelText.Number(watts, 0)} W" : null)));
        }

        shares.Children.Add(Share("Memory pressure", report.Memory.PressureShare, report.Memory.TotalBytes > 0 ? $"peak {LagText.Percent(report.Memory.PeakUsedShare)} used" : null));
        _report.Children.Add(Ui.Block(shares, 6));

        foreach (var finding in report.Findings)
        {
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 5, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(Shape.FillProperty, Severity(finding).Key("MutedText"));
            var row = new DockPanel();
            row.Children.Add(dot.Docked(Dock.Left));
            row.Children.Add(Ui.Stack(new TextBlock { Text = finding.Message, TextWrapping = TextWrapping.Wrap }, Ui.Note(finding.Tip).Placed(top: 2)));
            _report.Children.Add(Ui.Block(row, 8));
        }

        var rest = Ui.Stack();
        if (report.WorstMinutes.Count > 0)
        {
            rest.Children.Add(Ui.Stressed("Worst minutes: ", LagText.WorstMinutes(report)));
        }

        if (report.TopBackground.Count > 0)
        {
            rest.Children.Add(Ui.Stressed(report.Game is null ? "Busiest apps: " : "Busy in the background: ", LagText.Background(report)).Placed(top: rest.Children.Count > 0 ? 4 : 0));
        }

        if (rest.Children.Count > 0)
        {
            _report.Children.Add(Ui.Block(rest, 8));
        }
    }

    private static string? Max(double? celsius) => celsius is { } c ? $"max {PanelText.Number(c, 0)} °C" : null;

    private static Tone Severity(LagFinding finding) => finding.Severity switch { "high" => Tone.Bad, "medium" => Tone.Warn, _ => Tone.Normal };

    private static StackPanel Share(string label, double share, string? detail)
    {
        var line = new DockPanel();
        var figures = new TextBlock();
        figures.Colour("MutedText");
        figures.Inlines.Add(new Run(string.IsNullOrEmpty(detail) ? "" : detail + "   "));
        figures.Inlines.Add(new Run(LagText.Percent(share)));
        line.Children.Add(figures.Docked(Dock.Right));
        line.Children.Add(Ui.Title(label));
        var bar = new ProgressBar { Value = share * 100, Margin = new Thickness(0, 4, 0, 0) }.Named(label);
        bar.SetResourceReference(Control.ForegroundProperty, LagText.Share(share).Key("Primary"));
        return Ui.Stack(line, bar).Placed(top: 4, bottom: 4);
    }
}

/// <summary>The idle cooling check, folded. Reads only.</summary>
internal sealed class CoolingCard : Border
{
    private readonly NativeWindow _deck;
    private readonly Fold _fold = new("\uE9CA", "Cooling health");
    private readonly Button _check;
    private readonly StackPanel _result = Ui.Stack();

    public CoolingCard(NativeWindow deck)
    {
        _deck = deck;
        _check = Ui.Button("Check", () => _ = CheckAsync()).Placed(left: 12);
        _check.Height = 28;
        var top = new DockPanel();
        top.Children.Add(_check.Docked(Dock.Right));
        var note = Ui.Note("Shows whether the fans and thermal paste need service. Close games and heavy apps first; it takes a few seconds.");
        note.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(note);
        _fold.Body.Children.Add(Ui.Block(top));
        _fold.Body.Children.Add(_result);
        _fold.Say("Not checked yet");
        Child = _fold;
    }

    private async Task CheckAsync()
    {
        _check.IsEnabled = false;
        _check.Content = "Checking…";
        _fold.Say("Checking…");
        var (result, error) = await _deck.Source.AskAsync<CoolingCheckResult>(AgentProtocol.CoolingCheck, seconds: 30);
        _check.IsEnabled = true;
        _check.Content = "Check again";
        if (result is null)
        {
            _fold.Say("Not checked yet");
            _deck.Notify(error ?? "The check did not finish.", warn: true);
            return;
        }

        var (label, tone) = LagText.Verdict(result.Verdict);
        _fold.Say(label + (result.CpuTemperatureC is { } cpu ? $" · CPU {PanelText.Number(cpu, 0)} °C" : ""), tone == Tone.Bad ? Tone.Warn : tone);
        _result.Children.Clear();
        var readings = Ui.Note(LagText.Readings(result)).Placed(left: 8);
        readings.VerticalAlignment = VerticalAlignment.Center;
        var body = Ui.Stack(Ui.Line(Ui.Badge(label, tone), readings), new TextBlock { Text = result.Message, TextWrapping = TextWrapping.Wrap }.Placed(top: 6));
        if (result.Tip is { } tip)
        {
            body.Children.Add(Ui.Note(tip).Placed(top: 2));
        }

        _result.Children.Add(Ui.Block(body));
        _deck.Notify(
            $"Cooling check: {label.ToLowerInvariant()}{(result.Verdict == CoolingVerdict.Busy ? ". Close heavy apps and check again." : "")}",
            warn: result.Verdict != CoolingVerdict.Healthy);
    }
}
