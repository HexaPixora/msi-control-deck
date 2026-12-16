using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>One line of a session's graph: a value for each minute, null where there is none.</summary>
/// <param name="End">What stands beside the line's last point.</param>
/// <param name="Colour">A key of <see cref="DeckColours"/>.</param>
public sealed record SessionLine(string Name, string End, string Colour, IReadOnlyList<double?> Values)
{
    /// <summary>The unbroken runs of minutes with a value: the first one and how many.</summary>
    public IEnumerable<(int From, int Count)> Runs()
    {
        for (var i = 0; i < Values.Count; i++)
        {
            var from = i;
            while (i < Values.Count && Values[i] is not null)
            {
                i++;
            }

            if (i > from)
            {
                yield return (from, i - from);
            }
        }
    }
}

/// <summary>
/// What a graph of one or two sessions shows, minute by minute from their
/// start: its lines, the range from bottom to top, and the marks below.
/// </summary>
/// <param name="Band">The lower edge of a shaded band under the first line.</param>
/// <param name="HotAt">A dashed line from which it is too hot.</param>
public sealed record SessionPlot(IReadOnlyList<SessionLine> Lines, double Low, double High, string Unit, IReadOnlyList<double?>? Band = null, double? HotAt = null)
{
    public const string Fps = "fps", Temperature = "temperature", Cpu = "cpu", Gpu = "gpu", Fan = "fan";

    public static IReadOnlyList<Choice> OneViews { get; } = [new(Fps, "FPS", ""), new(Temperature, "Temperature", ""), new(Fan, "Fan", "")];

    public static IReadOnlyList<Choice> TwoViews { get; } = [new(Fps, "FPS", ""), new(Cpu, "CPU", "CPU temperature"), new(Gpu, "GPU", "GPU temperature"), new(Fan, "Fan", "")];

    public int Minutes { get; } = Math.Max(2, Lines.Max(l => l.Values.Count));

    /// <summary>The graph of one session, or null when nothing of it was read.</summary>
    public static SessionPlot? Of(GameSession session, string view) => view switch
    {
        Temperature => With([Line(session, Cpu, "CPU", "CPU", "Chart"), Line(session, Gpu, "GPU", "GPU", "Graphics")], view),
        Fan => With([Line(session, Fan, "Fan", "rpm", "Chart")], view),
        _ => With([Line(session, Fps, "Average", $"{SessionText.Figure(session.Minutes.LastOrDefault(m => m.Fps is not null)?.Fps)} FPS", "First")], view) is { } plot
            ? plot with { Band = [.. session.Minutes.Select(m => m.LowFps)] }
            : null,
    };

    /// <summary>Two sessions in one graph. Null when one of them has nothing of this kind.</summary>
    public static SessionPlot? Of(GameSession a, GameSession b, string view)
    {
        SessionLine[] lines = [Line(a, view, "A", "A", "First"), Line(b, view, "B", "B", "Second")];
        return lines.All(l => l.Values.Any(v => v is not null)) ? With(lines, view) : null;
    }

    /// <summary>Across, 0 to 1.</summary>
    public double X(int minute) => (double)minute / (Minutes - 1);

    /// <summary>Down from the top, 0 to 1.</summary>
    public double Y(double value) => 1 - ((Math.Clamp(value, Low, High) - Low) / (High - Low));

    public int Nearest(double x) => (int)Math.Round(Math.Clamp(x, 0, 1) * (Minutes - 1), MidpointRounding.AwayFromZero);

    /// <summary>"0", "60", "3.5k".</summary>
    public static string Scale(double value) => value >= 1000 ? (value / 1000).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "k" : PanelText.Number(value, 0);

    /// <summary>The marks below the graph; none so close to the end that it would be cut off.</summary>
    public IReadOnlyList<(int Minute, string Text)> Marks()
    {
        var step = Minutes switch { > 600 => 120, > 240 => 60, > 100 => 30, > 50 => 15, > 25 => 10, _ => 5 };
        var marks = new List<(int, string)> { (0, "Start") };
        for (var m = step; m < Minutes - (step * 0.45); m += step)
        {
            marks.Add((m, step >= 60 ? $"{m / 60} h" : $"{m} min"));
        }

        return marks;
    }

    private static SessionLine Line(GameSession session, string view, string name, string end, string colour) => new(name, end, colour,
    [
        .. session.Minutes.Select(m => view switch { Cpu => m.CpuC, Gpu => m.GpuC, Fan => m.FanRpm, _ => m.Fps }),
    ]);

    private static SessionPlot? With(IReadOnlyList<SessionLine> lines, string view)
    {
        var read = lines.Where(l => l.Values.Any(v => v is not null)).ToArray();
        if (read.Length == 0)
        {
            return null;
        }

        var most = read.SelectMany(l => l.Values).Max()!.Value;
        return view switch
        {
            Temperature or Cpu => new SessionPlot(read, 40, 100, "°C", HotAt: LagAnalyzer.CpuHotC),
            Gpu => new SessionPlot(read, 40, 100, "°C"),
            Fan => new SessionPlot(read, 0, Math.Max(6000, Math.Ceiling(most / 2000) * 2000), "rpm"),
            _ => new SessionPlot(read, 0, Math.Max(20, Math.Ceiling(most * 1.08 / 20) * 20), "FPS"),
        };
    }
}
