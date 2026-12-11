using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace ControlDeck.Agent;

/// <summary>
/// Identifies the program on the other end of the pipe. Commands that change
/// the system are accepted only from the tray app that ships with this agent.
/// The check is by file location, not by signature: it relies on the install
/// folder being writable only by administrators. Signature checking comes with
/// the installer.
/// </summary>
public static class CallerCheck
{
    private const string TrayAppFile = "ControlDeck.App.exe";

    public static string? GetClientPath(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid))
        {
            return null;
        }

        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public static bool IsTrayApp(string? clientPath) =>
        clientPath is not null &&
        TrustedTrayAppPaths(AppContext.BaseDirectory)
            .Any(trusted => string.Equals(Path.GetFullPath(clientPath), trusted, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Installed layout: the tray app sits beside the agent. Development
    /// layout: the same folder path with the project name swapped.
    /// </summary>
    public static IReadOnlyList<string> TrustedTrayAppPaths(string agentDirectory)
    {
        var directory = Path.GetFullPath(agentDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var paths = new List<string> { Path.Combine(directory, TrayAppFile) };
        if (directory.Contains("ControlDeck.Agent", StringComparison.OrdinalIgnoreCase))
        {
            paths.Add(Path.Combine(
                directory.Replace("ControlDeck.Agent", "ControlDeck.App", StringComparison.OrdinalIgnoreCase),
                TrayAppFile));
        }

        return paths;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);
}
