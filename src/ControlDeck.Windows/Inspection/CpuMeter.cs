using System.Management;
using System.Runtime.InteropServices;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// How fast the CPU runs and whether it is held back, from the counters Task
/// Manager uses: speed is the base clock times "% Processor Performance", and
/// "% Performance Limit" below 100 means heat, power or a cap is limiting it.
/// Read-only. Two samples are needed for a rate, so the first read after start
/// compares against the moment the meter was created.
/// </summary>
public sealed class CpuMeter : IDisposable
{
    private const string PerformancePath = @"\Processor Information(_Total)\% Processor Performance";
    private const string LimitPath = @"\Processor Information(_Total)\% Performance Limit";
    private const uint FormatDouble = 0x00000200;

    private readonly Lock _gate = new();
    private readonly int? _baseMhz = ReadBaseMhz();
    private IntPtr _query;
    private IntPtr _performance;
    private IntPtr _limit;
    private string? _error;

    public CpuMeter()
    {
        var status = PdhOpenQuery(null, IntPtr.Zero, out _query);
        if (status == 0) status = PdhAddEnglishCounter(_query, PerformancePath, IntPtr.Zero, out _performance);
        if (status == 0) status = PdhAddEnglishCounter(_query, LimitPath, IntPtr.Zero, out _limit);
        if (status == 0) status = PdhCollectQueryData(_query);
        if (status != 0)
        {
            _error = $"the CPU counters could not be opened (0x{status:X8})";
        }
    }

    public int? BaseMhz => _baseMhz;

    /// <summary>Returns (speed in MHz, performance limit in percent, error).</summary>
    public (int? SpeedMhz, double? LimitPercent, string? Error) Sample()
    {
        lock (_gate)
        {
            if (_error is not null || _query == IntPtr.Zero)
            {
                return (null, null, _error ?? "the CPU counters are closed");
            }

            if (PdhCollectQueryData(_query) is var status and not 0)
            {
                return (null, null, $"the CPU counters could not be read (0x{status:X8})");
            }

            var performance = Read(_performance);
            var limit = Read(_limit);
            int? speed = performance is { } p && _baseMhz is { } b ? (int)Math.Round(b * p / 100) : null;
            return (speed, limit is { } l ? Math.Round(l, 1) : null, null);
        }
    }

    private static double? Read(IntPtr counter) =>
        PdhGetFormattedCounterValue(counter, FormatDouble, out _, out var value) == 0 && value.CStatus == 0
            ? value.DoubleValue
            : null;

    private static int? ReadBaseMhz()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT MaxClockSpeed FROM Win32_Processor");
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    return Convert.ToInt32(item["MaxClockSpeed"]);
                }
            }
        }
        catch (ManagementException)
        {
        }

        return null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_query != IntPtr.Zero)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct CounterValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out CounterValue value);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
