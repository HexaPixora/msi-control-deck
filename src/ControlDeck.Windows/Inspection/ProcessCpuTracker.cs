using System.Diagnostics;
using ControlDeck.Core.Performance;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// CPU use per process name between two calls, as a percent of the whole CPU
/// (all cores), the way Task Manager shows it. Read-only.
/// </summary>
public sealed class ProcessCpuTracker
{
    private readonly int _cores = Environment.ProcessorCount;
    private Dictionary<int, (string Name, TimeSpan Cpu)> _last = [];
    private DateTime _lastAt = DateTime.UtcNow;

    /// <summary>Returns the busiest names since the last call, and every running process name.</summary>
    public (IReadOnlyList<ProcessCpu> Top, IReadOnlyList<string> Running) Sample(int top = 8)
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _lastAt).TotalMilliseconds * _cores;
        var current = new Dictionary<int, (string Name, TimeSpan Cpu)>();
        var perName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var running = new List<string>();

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

                    var name = process.ProcessName;
                    running.Add(name);
                    var cpu = process.TotalProcessorTime;
                    current[process.Id] = (name, cpu);
                    if (_last.TryGetValue(process.Id, out var before) && before.Name == name && elapsed > 0)
                    {
                        var used = (cpu - before.Cpu).TotalMilliseconds;
                        if (used > 0)
                        {
                            perName[name] = perName.GetValueOrDefault(name) + used / elapsed * 100;
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Exited, or a protected process whose times cannot be read.
                }
            }
        }

        _last = current;
        _lastAt = now;
        var busiest = perName
            .OrderByDescending(p => p.Value)
            .Take(top)
            .Select(p => new ProcessCpu(p.Key, Math.Round(Math.Min(p.Value, 100), 1)))
            .ToArray();
        return (busiest, running);
    }

    /// <summary>Running process names only, without timing anything (cheap).</summary>
    public static IReadOnlyList<string> RunningNames()
    {
        var names = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                names.Add(process.ProcessName);
            }
        }

        return names;
    }
}
