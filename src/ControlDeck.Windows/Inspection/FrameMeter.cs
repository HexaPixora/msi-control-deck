using System.Diagnostics;
using System.Runtime.InteropServices;
using ControlDeck.Core.Performance;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// Counts the frames one program shows, from the events Windows itself writes
/// about each frame (ETW, as PresentMon does). Nothing is loaded into the game
/// and its memory and files are never opened, so anti-cheat has nothing to
/// find. Windows filters the events before they are written: only "a frame was
/// handed over" of this one program. Needs administrator rights.
/// </summary>
public sealed unsafe class FrameMeter : IDisposable
{
    private const ushort DxgiPresent = 42, DxgiPresentMultiplane = 55, Direct3D9Present = 1, KernelPresent = 184;
    private const ulong KernelPresentKeyword = 0x8000000;
    private const byte Information = 4;
    private const int NameLength = 512;

    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid Direct3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid Kernel = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    /// <summary>A game that has shown nothing through Direct3D by then may use Vulkan or OpenGL.</summary>
    private static readonly TimeSpan AskKernelAfter = TimeSpan.FromSeconds(3);

    private readonly uint _pid;
    private readonly FrameRate _rate = new(Stopwatch.Frequency);
    private readonly FrameBook? _book;
    private readonly long _started = Stopwatch.GetTimestamp();

    // Windows keeps a pointer to it, so it must live as long as the reading thread.
    private readonly EventCallback _callback;
    private readonly Thread? _reader;
    private readonly ulong _session;
    private readonly ulong _trace;
    private volatile bool _direct3D;
    private bool _kernel;
    private bool _disposed;

    /// <param name="name">The name of the event session. One left over by a process that ended badly is closed first.</param>
    /// <param name="book">Is told about every frame too, for the game's history.</param>
    /// <param name="onlyKernel">Asks the graphics kernel at once, to check that way of counting.</param>
    public FrameMeter(int pid, string name, FrameBook? book = null, bool onlyKernel = false)
    {
        _pid = (uint)pid;
        _book = book;
        _callback = OnEvent;
        Stop(0, name);
        _trace = InvalidTrace;
        if (StartSession(name, out _session) is var started and not 0)
        {
            Error = $"Windows did not start counting frames (error {started}).";
            return;
        }

        var problem = onlyKernel ? 0 : Enable(Dxgi, 0, true, DxgiPresent, DxgiPresentMultiplane);
        problem = problem == 0 && !onlyKernel ? Enable(Direct3D9, 0, true, Direct3D9Present) : problem;
        if (problem != 0)
        {
            Error = $"Windows did not tell about frames (error {problem}).";
            return;
        }

        if (onlyKernel)
        {
            AskKernel();
        }

        fixed (char* text = name)
        {
            var log = new LogFile { LoggerName = text, Mode = RealTime | EventRecords | RawTime, Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
            _trace = OpenTrace(&log);
        }

        if (_trace == InvalidTrace)
        {
            Error = $"The frames could not be read (error {Marshal.GetLastPInvokeError()}).";
            return;
        }

        _reader = new Thread(ReadFrames) { IsBackground = true, Name = "Frames" };
        _reader.Start();
    }

    /// <summary>Why there is no reading, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Frames per second since the last call; null while the game shows none.</summary>
    public double? Read()
    {
        if (!_direct3D && !_kernel && Error is null && Stopwatch.GetElapsedTime(_started) > AskKernelAfter)
        {
            AskKernel();
        }

        return _rate.Read(Stopwatch.GetTimestamp());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_session != 0)
        {
            Stop(_session, null);
        }

        if (_trace != InvalidTrace)
        {
            CloseTrace(_trace);
        }

        _reader?.Join(TimeSpan.FromSeconds(3));
        GC.KeepAlive(_callback);
    }

    /// <summary>The kernel's events are about every program; the filter by program is done in <see cref="OnEvent"/>.</summary>
    private void AskKernel()
    {
        _kernel = true;
        if (Enable(Kernel, KernelPresentKeyword, false, KernelPresent) is var problem and not 0)
        {
            Error = $"Windows did not tell about frames (error {problem}).";
        }
    }

    /// <summary>Returns when the session is stopped.</summary>
    private void ReadFrames()
    {
        var trace = _trace;
        _ = ProcessTrace(&trace, 1, 0, 0);
    }

    private void OnEvent(EventRecord* record)
    {
        if (record->ProcessId != _pid)
        {
            return;
        }

        if (record->Provider == Dxgi && record->Id is DxgiPresent or DxgiPresentMultiplane)
        {
            _direct3D = true;
            Count(FrameSource.Dxgi, record->Time);
        }
        else if (record->Provider == Direct3D9 && record->Id == Direct3D9Present)
        {
            _direct3D = true;
            Count(FrameSource.Direct3D9, record->Time);
        }
        else if (record->Provider == Kernel && record->Id == KernelPresent)
        {
            Count(FrameSource.Kernel, record->Time);
        }
    }

    private void Count(FrameSource source, long at)
    {
        _rate.Add(source, at);
        _book?.Add(source, at);
    }

    private static int StartSession(string name, out ulong session)
    {
        var size = sizeof(SessionProperties) + (NameLength * sizeof(char));
        var properties = (SessionProperties*)NativeMemory.AllocZeroed((nuint)size);
        try
        {
            properties->Size = (uint)size;
            properties->Flags = TracedGuid;
            properties->Clock = PerformanceCounter;
            properties->BufferKb = 16;
            properties->MinimumBuffers = 4;
            properties->MaximumBuffers = 64;
            properties->LogFileMode = RealTime;
            properties->FlushSeconds = 1;
            properties->LoggerNameOffset = (uint)sizeof(SessionProperties);
            return StartTrace(out session, name, properties);
        }
        finally
        {
            NativeMemory.Free(properties);
        }
    }

    private static void Stop(ulong session, string? name)
    {
        var size = sizeof(SessionProperties) + (2 * NameLength * sizeof(char));
        var properties = (SessionProperties*)NativeMemory.AllocZeroed((nuint)size);
        try
        {
            properties->Size = (uint)size;
            properties->LoggerNameOffset = (uint)sizeof(SessionProperties);
            properties->LogFileNameOffset = (uint)(sizeof(SessionProperties) + (NameLength * sizeof(char)));
            _ = ControlTrace(session, name, properties, ControlStop);
        }
        finally
        {
            NativeMemory.Free(properties);
        }
    }

    private int Enable(Guid provider, ulong keywords, bool onlyThisProgram, params ReadOnlySpan<ushort> ids)
    {
        // EVENT_FILTER_EVENT_ID: whether to let them in, a reserved byte, how many, and the ids.
        var wanted = stackalloc ushort[ids.Length + 2];
        wanted[0] = 1;
        wanted[1] = (ushort)ids.Length;
        for (var i = 0; i < ids.Length; i++)
        {
            wanted[i + 2] = ids[i];
        }

        var pid = _pid;
        var filters = stackalloc FilterDescriptor[2];
        filters[0] = new FilterDescriptor { Data = (ulong)wanted, Size = (uint)((ids.Length + 2) * sizeof(ushort)), Type = FilterEventId };
        filters[1] = new FilterDescriptor { Data = (ulong)&pid, Size = sizeof(uint), Type = FilterPid };
        var options = new EnableParameters { Version = 2, Filters = filters, FilterCount = onlyThisProgram ? 2u : 1u };
        return EnableTrace(_session, &provider, ControlEnable, Information, keywords, 0, 0, &options);
    }

    private const uint TracedGuid = 0x20000, PerformanceCounter = 1, RealTime = 0x100, RawTime = 0x1000, EventRecords = 0x10000000;
    private const uint ControlEnable = 1, ControlStop = 1, FilterPid = 0x80000004, FilterEventId = 0x80000200;
    private const ulong InvalidTrace = ulong.MaxValue;

    private delegate void EventCallback(EventRecord* record);

    /// <summary>EVENT_TRACE_PROPERTIES.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SessionProperties
    {
        public uint Size, ProviderId;
        public ulong History;
        public long Time;
        public Guid Guid;
        public uint Clock, Flags;
        public uint BufferKb, MinimumBuffers, MaximumBuffers, MaximumFileMb, LogFileMode, FlushSeconds, EnableFlags;
        public int AgeLimit;
        public uint Buffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
        public nint Thread;
        public uint LogFileNameOffset, LoggerNameOffset;
    }

    /// <summary>EVENT_FILTER_DESCRIPTOR.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FilterDescriptor
    {
        public ulong Data;
        public uint Size, Type;
    }

    /// <summary>ENABLE_TRACE_PARAMETERS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct EnableParameters
    {
        public uint Version, Property, ControlFlags;
        public Guid Source;
        public FilterDescriptor* Filters;
        public uint FilterCount;
    }

    /// <summary>The parts of EVENT_RECORD used here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 112)]
    private struct EventRecord
    {
        [FieldOffset(12)]
        public uint ProcessId;
        [FieldOffset(16)]
        public long Time;
        [FieldOffset(24)]
        public Guid Provider;
        [FieldOffset(40)]
        public ushort Id;
    }

    /// <summary>The parts of EVENT_TRACE_LOGFILEW used here, in its 64-bit layout.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 448)]
    private struct LogFile
    {
        [FieldOffset(8)]
        public char* LoggerName;
        [FieldOffset(28)]
        public uint Mode;
        [FieldOffset(424)]
        public nint Callback;
    }

    [DllImport("advapi32.dll", EntryPoint = "StartTraceW", CharSet = CharSet.Unicode)]
    private static extern int StartTrace(out ulong session, string name, SessionProperties* properties);

    [DllImport("advapi32.dll", EntryPoint = "ControlTraceW", CharSet = CharSet.Unicode)]
    private static extern int ControlTrace(ulong session, string? name, SessionProperties* properties, uint control);

    [DllImport("advapi32.dll", EntryPoint = "EnableTraceEx2")]
    private static extern int EnableTrace(ulong session, Guid* provider, uint control, byte level, ulong anyKeyword, ulong allKeywords, uint timeout, EnableParameters* parameters);

    [DllImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)]
    private static extern ulong OpenTrace(LogFile* log);

    [DllImport("advapi32.dll")]
    private static extern int ProcessTrace(ulong* traces, uint count, nint from, nint to);

    [DllImport("advapi32.dll")]
    private static extern int CloseTrace(ulong trace);
}
