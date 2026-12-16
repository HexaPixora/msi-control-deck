using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>The last ten minutes of one kind of reading, with the values under the pointer.</summary>
public partial class HistoryChart : UserControl
{
    private HistoryGraph _graph = HistoryGraph.Temperature;
    private HistoryReport? _report;
    private string? _error;

    public HistoryChart()
    {
        InitializeComponent();
        Area.SizeChanged += (_, _) => PlaceMark();
    }

    internal HistoryGraph Graph
    {
        set
        {
            if (_graph != value)
            {
                _graph = value;
                Redraw();
            }
        }
    }

    internal void Show(HistoryReport? report, string? error)
    {
        // One missed answer keeps the last readings on screen.
        _report = report ?? _report;
        _error = error;
        Redraw();
    }

    private void Redraw()
    {
        if (_report is not { } report)
        {
            Note.Text = _error is null ? "Reading…" : $"Cannot read the history: {_error}";
            return;
        }

        var plot = new HistoryPlot(_graph, report);
        Area.Plot = plot;
        Note.Text = plot.HasReadings ? "" : _graph.Empty;
        HighText.Text = PanelText.Number(plot.High, 0);
        HalfText.Text = PanelText.Number((plot.High + plot.Low) / 2, _graph.Step < 2 ? 1 : 0);
        LowText.Text = PanelText.Number(plot.Low, 0);
        Oldest.Text = $"-{plot.Window.TotalMinutes:0} min";
        Middle.Text = $"-{plot.Window.TotalMinutes / 2:0} min";
        Totals.Text = string.Join("     ", plot.Lines.Where(l => l.Peak is not null).Select(l =>
            $"{(plot.Lines.Count > 1 ? l.Line.Label + " " : "")}average {PanelText.Number(l.Average, _graph.Digits)}, peak {PanelText.Number(l.Peak, _graph.Digits)} {_graph.Unit}"));
        AutomationProperties.SetName(this, string.Join("; ", plot.Lines.Select(l =>
            $"{l.Line.Label} now {PanelText.Number(plot.Latest is { } now ? l.Line.Pick(now) : null, _graph.Digits)} {_graph.Unit}")) + ". " + Totals.Text);
        PlaceMark();
        ShowValues();
    }

    private void PlaceMark()
    {
        var plot = Area.Plot;
        Mark.Text = plot?.Graph.MarkLabel ?? "";
        if (plot?.Graph.MarkAt is { } at)
        {
            Canvas.SetTop(Mark, plot.Y(at) * Area.ActualHeight - 16);
        }
    }

    private void ShowValues()
    {
        if (Area.Plot is not { } plot)
        {
            return;
        }

        var pointed = Area.Pointer is { } x ? plot.Nearest(x) : null;
        var sample = pointed ?? plot.Latest;
        When.Text = pointed is null ? $"last {plot.Window.TotalMinutes:0} minutes" : plot.Ago(pointed);
        Value(plot, 0, sample, FirstDot, FirstLabel, FirstValue, FirstUnit);
        Second.Visibility = plot.Lines.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (plot.Lines.Count > 1)
        {
            Value(plot, 1, sample, SecondDot, SecondLabel, SecondValue, SecondUnit);
        }
    }

    private static void Value(HistoryPlot plot, int index, HistorySample? sample, Ellipse dot, TextBlock label, TextBlock value, TextBlock unit)
    {
        var line = plot.Lines[index].Line;
        dot.SetResourceReference(Shape.FillProperty, line.Graphics ? "Graphics" : "Chart");
        label.Text = line.Label;
        value.Text = PanelText.Number(sample is null ? null : line.Pick(sample), plot.Graph.Digits);
        unit.Text = plot.Graph.Unit;
    }

    private void OnPointer(object sender, MouseEventArgs e)
    {
        if (Area.Plot is not { } plot || Area.ActualWidth < 1)
        {
            return;
        }

        // The line jumps to the nearest reading, the one whose values are shown.
        var nearest = plot.Nearest(e.GetPosition(Area).X / Area.ActualWidth);
        Area.Pointer = nearest is null ? null : Math.Clamp(plot.X(nearest), 0, 1);
        ShowValues();
    }

    private void OnPointerGone(object sender, MouseEventArgs e)
    {
        Area.Pointer = null;
        ShowValues();
    }
}
