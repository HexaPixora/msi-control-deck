using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>
/// The lag detective: records why games slow down and shows a short report.
/// The agent does the recording, so it keeps going while the window is closed.
/// </summary>
internal sealed class LagCard : Border
{
    private readonly LagDetective _lag;
    private readonly Action _openHistory;
    private readonly TextBlock _line = Ui.Note();
    private readonly Border _state = Ui.Badge("", Tone.Bad);
    private readonly TextBlock _clock = new() { FontSize = 12, FontWeight = FontWeights.Medium };
    private readonly Button _record;
    private readonly Border _problems;
    private readonly TextBlock _problem = Ui.Note(colour: "Warn");
    private readonly ContentControl _report = new() { Focusable = false };
    private LagReport? _shown;

    /// <param name="openHistory">Shows every session, not only the last one.</param>
    public LagCard(NativeWindow deck, Action openHistory)
    {
        (_lag, _openHistory) = (deck.Lag, openHistory);
        this.Styled("CardBox");
        this.Named("Lag detective");
        _record = Ui.Button("Record", () => _ = _lag.Status is { Recording: true } ? _lag.StopAsync() : _lag.StartAsync(), "PrimaryButton");
        _record.MinWidth = 104;
        _record.VerticalAlignment = VerticalAlignment.Center;

        var glyph = Ui.Glyph("", 18, "Brand");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(12), Child = glyph }.In("Muted");
        var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Shape.FillProperty, "Bad");
        _clock.Colour("Bad");
        _state.Child = Ui.Line(dot, _clock);
        _state.VerticalAlignment = VerticalAlignment.Center;
        var text = Ui.Stack(new TextBlock { Text = "Lag detective", FontSize = 15, FontWeight = FontWeights.SemiBold }, _line.Placed(top: 1));
        text.VerticalAlignment = VerticalAlignment.Center;
        var head = new DockPanel { Margin = new Thickness(16, 14, 16, 13) };
        head.Children.Add(tile.Docked(Dock.Left).Placed(right: 12));
        head.Children.Add(_record.Docked(Dock.Right).Placed(left: 12));
        head.Children.Add(_state.Docked(Dock.Right).Placed(left: 12));
        head.Children.Add(text);

        _problems = Ui.Block(_problem, 9);
        Child = Ui.Stack(head, _problems, _report);
        _lag.Changed += Redraw;
        _lag.Ticked += ShowClock;
        Redraw();
    }

    private void Redraw()
    {
        ShowClock();
        var status = _lag.Status;
        var recording = status is { Recording: true };
        _line.Text = status is null ? _lag.Error is null ? "Loading…" : "Cannot reach the background service"
            : recording || (status.LastReport is null && _lag.Games.Count == 0) ? LagText.Hint(status, _lag.TitleOf)
            : LagText.AutoRecords(_lag.Games, _lag.TitleOf);
        _record.ShowIf(status is not null);
        _record.IsEnabled = !_lag.IsBusy;
        _record.Styled(recording ? "StopButton" : "PrimaryButton");
        _record.Content = Ui.Line(Ui.Glyph(recording ? "" : "", recording ? 11 : 12).Placed(right: 7), new TextBlock { Text = recording ? "Stop" : "Record" });
        _record.Named(recording ? "Stop recording" : "Record");
        string?[] problems =
        [
            status?.GpuError is { } gpu ? $"Graphics card readings are missing: {gpu}." : null,
            _lag.Error is { } error ? $"Cannot reach the background service: {error}" : null,
        ];
        _problem.Text = string.Join(Environment.NewLine, problems.OfType<string>());
        _problems.ShowIf(_problem.Text.Length > 0);

        var report = recording ? status!.Current : status?.LastReport;
        if (!ReferenceEquals(report, _shown) || report is null)
        {
            _shown = report;
            _report.Content = report is null ? null : Report(report, recording);
        }
    }

    private void ShowClock()
    {
        _state.ShowIf(_lag.Status is { Recording: true });
        _clock.Text = $"Recording {LagText.Clock(_lag.Elapsed)}";
    }

    private Border Report(LagReport report, bool live)
    {
        var both = new Grid();
        both.ColumnDefinitions.Add(new ColumnDefinition());
        both.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
        both.Children.Add(Session(report, live).Placed(16, 14, 18, 17));
        both.Children.Add(new Border { Width = 1 }.In("Line").InColumn(1));
        both.Children.Add(Advice(report).Placed(18, 14, 16, 17).InColumn(2));
        var block = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = both };
        block.SetResourceReference(BorderBrushProperty, "Line");
        return block;
    }

    /// <summary>The game played last, and how much of the time it was held back by what.</summary>
    private StackPanel Session(LagReport report, bool live)
    {
        var started = report.StartedAt.LocalDateTime;
        var when = live ? "" : $" · {started:MMM d} {started:HH:mm}";
        var title = live ? "So far" : report.Game is { } game ? _lag.TitleOf(game) : "Last session";
        var head = new DockPanel();
        var badge = report.Findings.Count == 0
            ? Ui.Badge("No slowdown found", Tone.Ok)
            : Ui.Badge($"{report.Findings.Count} {(report.Findings.Count == 1 ? "cause" : "causes")}", Severity(report.Findings[0]));
        badge.VerticalAlignment = VerticalAlignment.Center;
        if (!live)
        {
            var all = Ui.Button("All sessions", _openHistory, hint: "Every time you played, with FPS and temperatures", glyph: "\uE81C");
            all.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(all.Docked(Dock.Right).Placed(left: 8));
        }

        head.Children.Add(badge.Docked(Dock.Right).Placed(left: 8));
        if (report.Game is { } played)
        {
            var icon = new AppIcon { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Title = _lag.TitleOf(played), Path = _lag.InfoOf(played)?.Path };
            head.Children.Add(icon.Docked(Dock.Left).Placed(right: 11));
        }

        var name = Ui.Title(title);
        name.FontWeight = FontWeights.SemiBold;
        head.Children.Add(Ui.Stack(name, Ui.Note(LagText.Duration(report.TotalSeconds) + when + (report.Trimmed ? " · last 2 hours only" : ""))));
        var session = Ui.Stack(head);
        if (report.Cpu.Available)
        {
            session.Children.Add(Share("CPU hot or held back", report.Cpu.ThrottledShare, Max(report.Cpu.MaxTemperatureC)));
        }

        if (report.Gpu.Available)
        {
            session.Children.Add(Share("GPU capped while busy", report.Gpu.CappedShare,
                LaptopDetails.Join(", ", Max(report.Gpu.MaxTemperatureC), report.Gpu.AveragePowerW is { } watts ? $"{PanelText.Number(watts, 0)} W" : null)));
        }

        session.Children.Add(Share("Memory pressure", report.Memory.PressureShare, report.Memory.TotalBytes > 0 ? $"peak {LagText.Percent(report.Memory.PeakUsedShare)} used" : null));
        return session;
    }

    private static StackPanel Advice(LagReport report)
    {
        var advice = Ui.Stack(new TextBlock { Text = report.Findings.Count == 0 ? "Nothing to fix" : "What to do", FontWeight = FontWeights.SemiBold });
        if (report.Findings.Count == 0)
        {
            advice.Children.Add(Ui.Note("Heat, power limits and memory did not slow this session down.").Placed(top: 6));
        }

        foreach (var finding in report.Findings)
        {
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(Shape.FillProperty, Severity(finding).Key("MutedText"));
            var message = Ui.Title(finding.Message);
            message.TextWrapping = TextWrapping.Wrap;
            var row = new DockPanel { Margin = new Thickness(0, 11, 0, 0) };
            row.Children.Add(dot.Docked(Dock.Left));
            row.Children.Add(Ui.Stack(message, Ui.Note(finding.Tip).Placed(top: 1)));
            advice.Children.Add(row);
        }

        if (report.WorstMinutes.Count > 0)
        {
            advice.Children.Add(Ui.Title("Worst minutes").Placed(top: 15));
            advice.Children.Add(new Minutes(report).Placed(top: 8, bottom: 5));
            var ends = new DockPanel();
            ends.Children.Add(Ui.Note(LagText.Duration(report.TotalSeconds)).Docked(Dock.Right).Placed(left: 8));
            ends.Children.Add(Ui.Note("Start").Docked(Dock.Left).Placed(right: 8));
            var which = Ui.Note(LagText.WorstMinutes(report));
            which.TextAlignment = TextAlignment.Center;
            ends.Children.Add(which);
            advice.Children.Add(ends);
        }

        if (report.TopBackground.Count > 0)
        {
            advice.Children.Add(Ui.Note((report.Game is null ? "Busiest apps: " : "Busy in the background: ") + LagText.Background(report)).Placed(top: 10));
        }

        return advice;
    }

    private static string? Max(double? celsius) => celsius is { } c ? $"max {PanelText.Number(c, 0)} °C" : null;

    private static Tone Severity(LagFinding finding) => finding.Severity switch { "high" => Tone.Bad, "medium" => Tone.Warn, _ => Tone.Normal };

    /// <summary>A part of the time as a bar.</summary>
    internal static StackPanel Share(string label, double share, string? detail)
    {
        var line = new DockPanel();
        var figures = new TextBlock();
        figures.Colour("MutedText");
        figures.Inlines.Add(new Run(string.IsNullOrEmpty(detail) ? "" : detail + "   "));
        var percent = new Run(LagText.Percent(share));
        percent.SetResourceReference(TextElement.ForegroundProperty, "Foreground");
        figures.Inlines.Add(percent);
        line.Children.Add(figures.Docked(Dock.Right));
        line.Children.Add(Ui.Title(label));
        var bar = new ProgressBar { Value = share * 100, Margin = new Thickness(0, 6, 0, 0) }.Named(label);
        bar.SetResourceReference(Control.ForegroundProperty, LagText.Share(share).Key("Brand"));
        return Ui.Stack(line, bar).Placed(top: 13);
    }

    /// <summary>The session as a line, with its worst minutes marked where they were.</summary>
    private sealed class Minutes : Grid
    {
        public Minutes(LagReport report)
        {
            Height = 11;
            Children.Add(new Border { CornerRadius = new CornerRadius(4) }.In("Track"));
            var minutes = Math.Max(1, report.TotalSeconds / 60);
            foreach (var worst in report.WorstMinutes.Where(m => m.Minute < minutes))
            {
                var mark = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }.In("Bad", 0.35 + 0.65 * worst.ProblemShare);
                SizeChanged += (_, e) =>
                {
                    mark.Width = Math.Max(6, e.NewSize.Width / minutes);
                    mark.Margin = new Thickness(Math.Min(e.NewSize.Width - mark.Width, worst.Minute / minutes * e.NewSize.Width), 0, 0, 0);
                };
                Children.Add(mark);
            }
        }
    }
}

/// <summary>The idle cooling check. Reads only.</summary>
internal sealed class CoolingCard : Border
{
    private readonly NativeWindow _deck;
    private readonly Section _section = new("", "Cooling health") { Aside = Ui.Badge("Not checked yet", Tone.Normal) };
    private readonly Button _check;
    private readonly StackPanel _result = Ui.Stack();

    public CoolingCard(NativeWindow deck)
    {
        _deck = deck;
        _check = Ui.Button("Check cooling", Check, glyph: "").Placed(top: 14);
        _check.HorizontalAlignment = HorizontalAlignment.Left;
        _result.Children.Add(Ui.Note("Shows whether the fans and thermal paste need service. Close games and heavy apps first; it takes a few seconds."));
        _section.Body.Children.Add(_result);
        _section.Body.Children.Add(_check);
        Child = _section;
    }

    private async void Check() => await _check.RunAsync("Checking", async () =>
    {
        var (result, error) = await _deck.Source.AskAsync<CoolingCheckResult>(AgentProtocol.CoolingCheck, seconds: 30);
        if (result is null)
        {
            _deck.Notify(error ?? "The check did not finish.", warn: true);
            return null;
        }

        var (label, tone) = LagText.Verdict(result.Verdict);
        _section.Aside = Ui.Badge(label, tone);
        _result.Children.Clear();
        _result.Children.Add(new TextBlock { Text = result.Message, TextWrapping = TextWrapping.Wrap });
        if (result.Tip is { } tip)
        {
            _result.Children.Add(Ui.Note(tip).Placed(top: 3));
        }

        _result.Children.Add(Ui.Note(LagText.Readings(result)).Placed(top: 8));
        _deck.Notify(
            $"Cooling check: {label.ToLowerInvariant()}{(result.Verdict == CoolingVerdict.Busy ? ". Close heavy apps and check again." : "")}",
            warn: result.Verdict != CoolingVerdict.Healthy);
        return "Checked";
    });
}
