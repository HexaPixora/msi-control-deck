using System.Collections.Concurrent;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using ControlDeck.Core.Models;

namespace ControlDeck.Windows.Inspection;

/// <summary>Read-only view of processes, services and memory.</summary>
public sealed class SystemInspector
{
    private readonly ConcurrentDictionary<string, (string? Description, string? Company)> _fileInfo =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public IReadOnlyList<ProcessSample> SampleProcesses()
    {
        var samples = new List<ProcessSample>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == 0)
                    {
                        continue;
                    }

                    var path = TryGetImagePath(process.Id);
                    var (description, company) = path is null ? (null, null) : _fileInfo.GetOrAdd(path, ReadFileInfo);
                    samples.Add(new ProcessSample(
                        process.Id,
                        process.ProcessName,
                        path,
                        description,
                        company,
                        process.PrivateMemorySize64,
                        process.WorkingSet64));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The process exited between enumeration and inspection.
                }
            }
        }

        return samples;
    }

    public IReadOnlyList<ServiceInfo> SampleRunningServices()
    {
        var result = new List<ServiceInfo>();
        using var searcher = new ManagementObjectSearcher(
            @"root\CIMV2",
            "SELECT Name, DisplayName, StartMode, ProcessId, PathName, Description FROM Win32_Service WHERE State = 'Running'");
        foreach (var item in searcher.Get().Cast<ManagementObject>())
        {
            using (item)
            {
                result.Add(new ServiceInfo(
                    (string)item["Name"],
                    item["DisplayName"] as string ?? (string)item["Name"],
                    item["StartMode"] as string ?? "Unknown",
                    Convert.ToInt32(item["ProcessId"] ?? 0),
                    ExtractExecutable(item["PathName"] as string),
                    item["Description"] as string));
            }
        }

        return result.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public MemoryOverview SampleMemory()
    {
        var info = new PerformanceInformation { Size = (uint)Marshal.SizeOf<PerformanceInformation>() };
        if (!GetPerformanceInfo(ref info, info.Size))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        var page = (long)info.PageSize;
        return new MemoryOverview(
            TotalBytes: (long)info.PhysicalTotal * page,
            AvailableBytes: (long)info.PhysicalAvailable * page,
            CommitUsedBytes: (long)info.CommitTotal * page,
            CommitLimitBytes: (long)info.CommitLimit * page,
            SystemCacheBytes: (long)info.SystemCache * page);
    }

    /// <summary>Pulls the executable out of a service command line such as <c>"C:\a b\x.exe" -k arg</c>.</summary>
    public static string? ExtractExecutable(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var text = commandLine.Trim();
        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }

        var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? text[..(exe + 4)] : text.Split(' ')[0];
    }

    private static (string?, string?) ReadFileInfo(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return (NullIfBlank(info.FileDescription), NullIfBlank(info.CompanyName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? TryGetImagePath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const int ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(ref PerformanceInformation info, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }
}
