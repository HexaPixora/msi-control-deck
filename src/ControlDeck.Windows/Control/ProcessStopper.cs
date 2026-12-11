using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;
using ControlDeck.Core.Models;

namespace ControlDeck.Windows.Control;

/// <summary>
/// Ends processes and stops services. It does no policy checks of its own;
/// callers must pass only items that <see cref="StopPolicy"/> allowed.
/// </summary>
public sealed class ProcessStopper
{
    private static readonly TimeSpan ServiceTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    public StopResult StopApp(AppInfo app)
    {
        var failures = new List<string>();
        var stoppedServices = new List<string>();

        // Services first: a service manager would otherwise restart a killed service process.
        foreach (var service in app.Services)
        {
            var error = TryStopService(service);
            if (error is null)
            {
                stoppedServices.Add(service);
            }
            else
            {
                failures.Add(error);
            }
        }

        var ended = 0;
        foreach (var pid in app.Pids)
        {
            try
            {
                using var process = Process.GetProcessById(pid);

                // Guard against the pid having been reused by another program since sampling.
                if (app.ExePath is not null && !SamePath(TryGetPath(process), app.ExePath))
                {
                    continue;
                }

                process.Kill(entireProcessTree: true);
                if (process.WaitForExit(ExitTimeout))
                {
                    ended++;
                }
                else
                {
                    failures.Add($"Process {pid} did not exit in time.");
                }
            }
            catch (ArgumentException)
            {
                // Already gone, which is the goal.
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or AggregateException)
            {
                failures.Add($"Process {pid}: {ex.Message}");
            }
        }

        var stopped = failures.Count == 0;
        var message = stopped
            ? $"{app.Name} stopped."
            : $"{app.Name} was only partly stopped.";
        return new StopResult(stopped, message, ended, stoppedServices, failures);
    }

    public StopResult StopService(ServiceInfo service)
    {
        var error = TryStopService(service.Name);
        return error is null
            ? new StopResult(true, $"{service.DisplayName} stopped.", 0, [service.Name], [])
            : new StopResult(false, error, 0, [], [error]);
    }

    /// <summary>Returns null on success, otherwise a message.</summary>
    private static string? TryStopService(string name)
    {
        try
        {
            using var controller = new ServiceController(name);
            if (controller.Status is ServiceControllerStatus.Stopped)
            {
                return null;
            }

            var running = controller.DependentServices
                .Where(d => d.Status != ServiceControllerStatus.Stopped)
                .Select(d => d.DisplayName)
                .ToArray();
            if (running.Length > 0)
            {
                return $"Service {name} was left running because these depend on it: {string.Join(", ", running)}.";
            }

            if (!controller.CanStop)
            {
                return $"Service {name} does not accept a stop request.";
            }

            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, ServiceTimeout);
            return null;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            return $"Service {name} did not stop within {ServiceTimeout.TotalSeconds:N0} seconds.";
        }
        catch (InvalidOperationException ex)
        {
            var detail = ex.InnerException is Win32Exception { NativeErrorCode: 5 }
                ? "access denied; the agent needs Administrator rights"
                : ex.InnerException?.Message ?? ex.Message;
            return $"Service {name}: {detail}";
        }
    }

    private static string? TryGetPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool SamePath(string? a, string b) =>
        a is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
