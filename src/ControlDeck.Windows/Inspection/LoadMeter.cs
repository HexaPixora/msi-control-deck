using System.Runtime.InteropServices;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// How busy the CPU is and how often Windows has to read memory back from disk
/// (hard page faults), from the Windows performance counters. Read-only. Rates
/// need two collections, so the first sample compares against creation time.
/// </summary>
public sealed class LoadMeter : IDisposable
{
    private const string BusyPath = @"\Processor(_Total)\% Processor Time";
    private const string HardFaultsPath = @"\Memory\Pages Input/sec";
    private const uint FormatDouble = 0x00000200;

    private readonly Lock _gate = new();
    private IntPtr _query;
    private IntPtr _busy;
    private IntPtr _hardFaults;
    private readonly string? _error;

    public LoadMeter()
    {
        var status = PdhOpenQuery(null, IntPtr.Zero, out _query);
        if (status == 0) status = PdhAddEnglishCounter(_query, BusyPath, IntPtr.Zero, out _busy);
        if (status == 0) status = PdhAddEnglishCounter(_query, HardFaultsPath, IntPtr.Zero, out _hardFaults);
        if (status == 0) status = PdhCollectQueryData(_query);
        if (status != 0)
        {
            _error = $"the load counters could not be opened (0x{status:X8})";
        }
    }

    /// <summary>Returns (CPU busy percent, pages read from disk per second, error).</summary>
    public (double? BusyPercent, double? HardFaultsPerSecond, string? Error) Sample()
    {
        lock (_gate)
        {
            if (_error is not null || _query == IntPtr.Zero)
            {
                return (null, null, _error ?? "the load counters are closed");
            }

            if (PdhCollectQueryData(_query) is var status and not 0)
            {
                return (null, null, $"the load counters could not be read (0x{status:X8})");
            }

            var busy = Read(_busy);
            var faults = Read(_hardFaults);
            return (busy is { } b ? Math.Round(Math.Clamp(b, 0, 100), 1) : null, faults is { } f ? Math.Round(f, 1) : null, null);
        }
    }

    private static double? Read(IntPtr counter) =>
        PdhGetFormattedCounterValue(counter, FormatDouble, out _, out var value) == 0 && value.CStatus == 0
            ? value.DoubleValue
            : null;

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
