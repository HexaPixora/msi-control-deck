using System.Diagnostics;
using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;

namespace ControlDeck.App;

/// <summary>Outcome of a stop request, as the page expects it.</summary>
internal sealed record StopOutcome(bool Ok, object? Data, string? Error);

/// <summary>
/// Stops an app in two stages. First its windows are asked to close, the
/// same as clicking X, which has to happen here because the agent may run
/// as a service with no access to the desktop. If a window is still open
/// afterwards (a save prompt, or an app that hides to the tray) nothing is
/// ended unless the user chose Force stop. Then the agent stops the app's
/// services and ends whatever is left.
/// </summary>
internal static class AppCloser
{
    public static async Task<StopOutcome> StopAsync(AgentClient agent, string? key, bool force)
    {
        var list = await agent.SendAsync(AgentProtocol.Apps, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        if (!list.Ok || list.Data is null)
        {
            return new StopOutcome(false, null, list.Error ?? "agent did not return the app list");
        }

        var app = list.Data.Value.Deserialize<List<AppInfo>>(AgentProtocol.Json)!
            .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (app is null)
        {
            return new StopOutcome(true, new { stopped = true, message = "That app is no longer running." }, null);
        }

        if (!force && !app.IsProtected)
        {
            var stillOpen = await Task.Run(() => CloseWindows(app.Pids, TimeSpan.FromSeconds(5))).ConfigureAwait(false);
            if (stillOpen)
            {
                return new StopOutcome(true, new
                {
                    stopped = false,
                    needsForce = true,
                    message = $"{app.Name} was asked to close but is still running. It may be waiting for you to save, or it keeps running in the background.",
                }, null);
            }
        }

        var response = await agent.SendAsync(AgentProtocol.StopApp, TimeSpan.FromSeconds(60), app.Key).ConfigureAwait(false);
        return new StopOutcome(response.Ok, response.Data, response.Error);
    }

    /// <summary>Asks every window of these processes to close; returns true if any windowed process is still alive after the wait.</summary>
    private static bool CloseWindows(IReadOnlyList<int> pids, TimeSpan wait)
    {
        var windowed = new List<Process>();
        var refused = false;
        foreach (var pid in pids)
        {
            try
            {
                var process = Process.GetProcessById(pid);
                if (process.MainWindowHandle == IntPtr.Zero)
                {
                    process.Dispose();
                }
                else if (process.CloseMainWindow())
                {
                    windowed.Add(process);
                }
                else
                {
                    // A dialog is open in front of the window, or the app runs
                    // elevated and ignores us. Either way it was not closed politely.
                    refused = true;
                    process.Dispose();
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Gone already, or not ours to inspect.
            }
        }

        var deadline = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < deadline && windowed.Any(p => !p.HasExited))
        {
            Thread.Sleep(200);
        }

        var stillOpen = refused || windowed.Any(p => !p.HasExited);
        windowed.ForEach(p => p.Dispose());
        return stillOpen;
    }
}
