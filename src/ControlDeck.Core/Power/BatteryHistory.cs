using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ControlDeck.Core.Panel;

namespace ControlDeck.Core.Power;

/// <summary>What the battery held when full, over the days Windows measured it.</summary>
public sealed record CapacityReading(DateOnly From, DateOnly To, double FullWh, double DesignWh)
{
    public double PercentOfNew => FullWh / DesignWh * 100;
}

/// <summary>
/// The battery's capacity over the months, from Windows' own record
/// ("powercfg /batteryreport /xml"), oldest first. Windows keeps it since it
/// was installed, so nothing has to be recorded here.
/// </summary>
public sealed record BatteryHistory(IReadOnlyList<CapacityReading> Readings)
{
    /// <summary>The lowest and highest value of the graph, on whole tens with room around the line.</summary>
    public double Low => Readings.Count == 0 ? 0 : Math.Max(0, Math.Floor((Readings.Min(r => r.FullWh) - 2) / 10) * 10);

    public double High => Readings.Count == 0 ? 10 : Math.Ceiling((Readings.Max(r => r.FullWh) + 1) / 10) * 10;

    /// <summary>Null when the text is not a battery report.</summary>
    public static BatteryHistory? Parse(string xml)
    {
        XElement root;
        try
        {
            root = XElement.Parse(xml);
        }
        catch (XmlException)
        {
            return null;
        }

        if (root.Name.LocalName != "BatteryReport")
        {
            return null;
        }

        var readings = new List<CapacityReading>();
        foreach (var entry in root.Descendants().Where(e => e.Name.LocalName == "HistoryEntry"))
        {
            // What an earlier battery held says nothing about this one.
            if ((string?)entry.Attribute("BatteryChanged") is "1" or "true")
            {
                readings.Clear();
            }

            // Days on which Windows saw no battery come with zeros.
            if (Day(entry, "LocalStartDate") is { } from && Day(entry, "LocalEndDate") is { } to &&
                Wh(entry, "FullChargeCapacity") is { } full && Wh(entry, "DesignCapacity") is { } design)
            {
                readings.Add(new CapacityReading(from, to, full, design));
            }
        }

        // Windows goes from weeks to days near the end, and both can end on the same day: the later one counts.
        return new BatteryHistory([.. readings.GroupBy(r => r.To).Select(day => day.Last()).OrderBy(r => r.To)]);
    }

    /// <summary>Where a reading goes from left to right, 0 to 1. Days count, so a week and a day are not equally wide.</summary>
    public double X(CapacityReading reading)
    {
        var first = Readings[0].To.DayNumber;
        var days = Readings[^1].To.DayNumber - first;
        return days == 0 ? 1 : (double)(reading.To.DayNumber - first) / days;
    }

    /// <summary>Where a capacity goes from top to bottom, 0 to 1.</summary>
    public double Y(double wh) => 1 - (wh - Low) / (High - Low);

    public CapacityReading? Nearest(double x) => Readings.Count == 0 ? null : Readings.MinBy(r => Math.Abs(X(r) - x));

    /// <summary>The whole story in a sentence or two.</summary>
    public string Summary()
    {
        if (Readings.Count == 0)
        {
            return "Windows has no record of this battery yet.";
        }

        var (first, last) = (Readings[0], Readings[^1]);
        var now = $"Holds {PanelText.Number(last.FullWh, 1)} Wh, {PanelText.Number(last.PercentOfNew, 0)}% of new.";
        if (last.To.DayNumber - first.To.DayNumber < 28)
        {
            return now;
        }

        var change = Math.Round(last.FullWh - first.FullWh, 1);
        var since = DayText(first.From);
        return change switch
        {
            <= -0.1 => $"{now} That is {PanelText.Number(-change, 1)} Wh less than on {since}.",
            >= 0.1 => $"{now} That is {PanelText.Number(change, 1)} Wh more than on {since}.",
            _ => $"{now} The same as on {since}.",
        };
    }

    public static string DayText(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("en-US"));

    private static DateOnly? Day(XElement entry, string name) =>
        DateTime.TryParse((string?)entry.Attribute(name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? DateOnly.FromDateTime(at) : null;

    private static double? Wh(XElement entry, string name) =>
        double.TryParse((string?)entry.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var mwh) && mwh > 0 ? mwh / 1000 : null;
}
