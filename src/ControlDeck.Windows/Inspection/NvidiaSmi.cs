using System.Diagnostics;
using ControlDeck.Core.Performance;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// Reads the NVIDIA graphics card through nvidia-smi, which ships with the
/// driver. Queries only: nothing here sets clocks or power limits.
/// </summary>
public static class NvidiaSmi
{
    public static string? FindTool()
    {
        string[] candidates =
        [
            Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Arguments for one reading, or for one every <paramref name="intervalMs"/> when given.</summary>
    public static string Arguments(int? intervalMs = null) =>
        $"--query-gpu={GpuReading.QueryFields} --format=csv,noheader,nounits" +
        (intervalMs is { } ms ? $" --loop-ms={ms}" : "");

    /// <summary>Takes one reading; returns it or the reason it failed.</summary>
    public static (GpuReading? Reading, string? Error) ReadOnce(TimeSpan timeout)
    {
        var tool = FindTool();
        if (tool is null)
        {
            return (null, "nvidia-smi was not found");
        }

        try
        {
            using var process = Process.Start(Start(tool, Arguments()))!;
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                process.Kill();
                return (null, "nvidia-smi did not answer in time");
            }

            var line = output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            return GpuReading.Parse(line) is { } reading ? (reading, null) : (null, $"nvidia-smi gave an unexpected answer: {line}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (null, $"nvidia-smi could not run: {ex.Message}");
        }
    }

    internal static ProcessStartInfo Start(string tool, string arguments) => new(tool, arguments)
    {
        CreateNoWindow = true,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
}

/// <summary>
/// One nvidia-smi process left running in loop mode, so a recording does not
/// start a new process every second. Keeps the latest line it printed.
/// </summary>
public sealed class NvidiaSmiStream : IDisposable
{
    private readonly Process? _process;
    private volatile GpuReading? _latest;
    private long _latestTicks;

    public NvidiaSmiStream(int intervalMs = 1000)
    {
        var tool = NvidiaSmi.FindTool();
        if (tool is null)
        {
            Error = "nvidia-smi was not found";
            return;
        }

        try
        {
            _process = Process.Start(NvidiaSmi.Start(tool, NvidiaSmi.Arguments(intervalMs)));
            if (_process is null)
            {
                Error = "nvidia-smi could not start";
                return;
            }

            _process.OutputDataReceived += (_, e) =>
            {
                if (GpuReading.Parse(e.Data) is { } reading)
                {
                    _latest = reading;
                    Interlocked.Exchange(ref _latestTicks, DateTime.UtcNow.Ticks);
                }
            };
            _process.ErrorDataReceived += (_, _) => { };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Error = $"nvidia-smi could not run: {ex.Message}";
        }
    }

    public string? Error { get; private set; }

    /// <summary>The latest reading if it is fresh enough, otherwise null.</summary>
    public GpuReading? Latest(TimeSpan maxAge)
    {
        if (_process is { HasExited: true } && Error is null)
        {
            Error = "nvidia-smi stopped";
        }

        var age = DateTime.UtcNow - new DateTime(Interlocked.Read(ref _latestTicks), DateTimeKind.Utc);
        return age <= maxAge ? _latest : null;
    }

    public void Dispose()
    {
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }

        _process.Dispose();
    }
}
