using System.Diagnostics;
using System.IO;
using ControlDeck.Core.Power;

namespace ControlDeck.App;

/// <summary>Asks Windows for its own record of the battery's capacity. Needs no administrator rights and changes nothing.</summary>
internal static class BatteryHistoryReader
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public static async Task<(BatteryHistory? History, string? Error)> ReadAsync()
    {
        // The report also holds the battery's serial number, so it does not stay on the drive.
        var file = Path.Combine(Path.GetTempPath(), $"ControlDeck-battery-{Guid.NewGuid():N}.xml");
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe")) { CreateNoWindow = true, UseShellExecute = false };
            foreach (var part in new[] { "/batteryreport", "/xml", "/output", file })
            {
                start.ArgumentList.Add(part);
            }

            using var process = Process.Start(start);
            if (process is null)
            {
                return (null, "Windows' battery report did not start.");
            }

            using var patience = new CancellationTokenSource(Patience);
            try
            {
                await process.WaitForExitAsync(patience.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
                return (null, "Windows took too long to write its battery report.");
            }

            if (process.ExitCode != 0 || !File.Exists(file))
            {
                return (null, "Windows could not write its battery report.");
            }

            return BatteryHistory.Parse(await File.ReadAllTextAsync(file)) is { } history
                ? (history, null)
                : (null, "Windows' battery report could not be read.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (null, ex.Message);
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Battery report not deleted: {ex.Message}");
            }
        }
    }
}
