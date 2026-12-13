using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>One line of a history graph. <paramref name="Graphics"/> draws it in the graphics card's colour.</summary>
public sealed record HistoryLine(string Label, Func<HistorySample, double?> Pick, bool Graphics = false);

/// <summary>What a history graph shows: its lines, the range it always covers and an optional reference line.</summary>
public sealed record HistoryGraph(
    string Unit,
    IReadOnlyList<HistoryLine> Lines,
    double Low,
    double High,
    double Step,
    int Digits,
    string Empty,
    double? MarkAt = null,
    string? MarkLabel = null)
{
    public static HistoryGraph Temperature { get; } = new(
        "°C", [new("CPU", s => s.CpuTemperatureC), new("GPU", s => s.GpuTemperatureC, Graphics: true)], 40, 100, 10, 0,
        "The firmware has not reported temperatures yet.", 90, "90 hot");

    public static HistoryGraph Speed { get; } = new(
        "GHz", [new("CPU", s => s.CpuSpeedGhz)], 0, 5, 1, 1, "Windows has not reported the CPU speed yet.");

    public static HistoryGraph Fan { get; } = new(
        "rpm", [new("Fan", s => s.FanRpm)], 0, 6000, 1000, 0, "The firmware has not reported the fan yet.");

    public static HistoryGraph GraphicsPower { get; } = new(
        "W", [new("GPU", s => s.GpuPowerW, Graphics: true)], 0, 40, 10, 1, "Read only while this graph is open; the first readings take a few seconds.");

    public static HistoryGraph Load { get; } = new(
        "%", [new("CPU", s => s.CpuLoadPercent), new("GPU", s => s.GpuLoadPercent, Graphics: true)], 0, 100, 10, 0, "No load readings yet.");

    /// <summary>Only these two wake the graphics card for its readings; it can sleep while the others are open.</summary>
    public bool ReadsGraphicsCard => this == GraphicsPower || this == Load;
}

/// <summary>A point of the drawing: 0 to 1 from left to right, and 0 to 1 from top to bottom.</summary>
public readonly record struct PlotPoint(double X, double Y);

/// <summary>One line ready to draw: its unbroken runs, and the average and peak of its readings.</summary>
public sealed record PlotLine(HistoryLine Line, IReadOnlyList<IReadOnlyList<PlotPoint>> Runs, double? Average, double? Peak);

/// <summary>
/// Works out where a history graph's lines go. The range grows to fit the
/// readings, and a gap longer than a few samples (a restart, sleep, or a sensor
/// not read) breaks the line.
/// </summary>
public sealed class HistoryPlot
{
    private readonly IReadOnlyList<HistorySample> _samples;
    private readonly DateTimeOffset _start;
    private readonly TimeSpan _window;

    public HistoryPlot(HistoryGraph graph, HistoryReport report)
    {
        Graph = graph;
        _samples = report.Samples;
        _window = TimeSpan.FromSeconds(Math.Max(1, report.Capacity * report.IntervalSeconds));
        End = _samples.Count > 0 ? _samples[^1].At : DateTimeOffset.UtcNow;
        _start = End - _window;

        var readings = graph.Lines.Select(line => _samples.Select(line.Pick).OfType<double>().ToArray()).ToArray();
        (Low, High) = (graph.Low, graph.High);
        foreach (var value in readings.SelectMany(r => r))
        {
            Low = Math.Min(Low, Math.Floor(value / graph.Step) * graph.Step);
            High = Math.Max(High, Math.Ceiling(value / graph.Step) * graph.Step);
        }

        Lines = [.. graph.Lines.Select((line, i) => new PlotLine(line, Runs(line), readings[i].Length > 0 ? readings[i].Average() : null, readings[i].Length > 0 ? readings[i].Max() : null))];
        HasReadings = readings.Any(r => r.Length > 0);
    }

    public HistoryGraph Graph { get; }

    public double Low { get; }

    public double High { get; }

    public DateTimeOffset End { get; }

    public TimeSpan Window => _window;

    public bool HasReadings { get; }

    public IReadOnlyList<PlotLine> Lines { get; }

    public HistorySample? Latest => _samples.Count > 0 ? _samples[^1] : null;

    public double Y(double value) => 1 - (value - Low) / (High - Low);

    public double X(HistorySample sample) => (sample.At - _start) / _window;

    /// <summary>The reading nearest to a place along the graph, 0 to 1.</summary>
    public HistorySample? Nearest(double x) =>
        _samples.Count == 0 ? null : _samples.MinBy(s => Math.Abs(X(s) - x));

    /// <summary>Minutes and seconds before the newest reading, such as "-3:20".</summary>
    public string Ago(HistorySample sample)
    {
        var seconds = Math.Max(0, (int)Math.Round((End - sample.At).TotalSeconds));
        return $"-{seconds / 60}:{seconds % 60:00}";
    }

    private List<IReadOnlyList<PlotPoint>> Runs(HistoryLine line)
    {
        var spacing = _samples.Count > 1 ? (_samples[^1].At - _samples[0].At) / (_samples.Count - 1) : TimeSpan.FromSeconds(2);
        var longest = spacing * 3 + TimeSpan.FromSeconds(1);
        var runs = new List<IReadOnlyList<PlotPoint>>();
        List<PlotPoint>? run = null;
        var previous = DateTimeOffset.MinValue;
        foreach (var sample in _samples)
        {
            if (line.Pick(sample) is not { } value || sample.At < _start)
            {
                run = null;
                continue;
            }

            if (run is null || sample.At - previous > longest)
            {
                run = [];
                runs.Add(run);
            }

            run.Add(new PlotPoint(X(sample), Y(value)));
            previous = sample.At;
        }

        return runs;
    }
}
