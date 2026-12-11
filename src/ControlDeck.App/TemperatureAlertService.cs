using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Performance;

namespace ControlDeck.App;

/// <summary>
/// The optional temperature alert. While it is switched on in Settings it
/// reads the agent's newest sample every few seconds (no new sensor reads:
/// the agent already keeps them) and raises <see cref="Fired"/> when the CPU
/// has stayed above the limit for a minute, at most once every ten minutes.
/// While it is off it only re-reads the settings file.
/// </summary>
internal sealed class TemperatureAlertService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly AgentClient _agent = new();
    private readonly TemperatureAlert _rule = new();
    private readonly CancellationTokenSource _stop = new();

    public TemperatureAlertService() => _ = Task.Run(LoopAsync);

    /// <summary>Raised on a worker thread with the message to show.</summary>
    public event Action<string>? Fired;

    /// <summary>Reads <c>tempAlert: { enabled, limitC }</c> from the panel's settings.</summary>
    internal static (bool Enabled, int LimitC) ReadSettings(JsonElement settings)
    {
        if (!settings.TryGetProperty("tempAlert", out var alert) || alert.ValueKind != JsonValueKind.Object)
        {
            return (false, TemperatureAlert.DefaultLimitC);
        }

        var enabled = alert.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.True;
        int? limit = alert.TryGetProperty("limitC", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var l) ? l : null;
        return (enabled, TemperatureAlert.ClampLimit(limit));
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await CheckAsync();
                await Task.Delay(PollInterval, _stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                // A reply in an unexpected shape: try again on the next round.
            }
        }
    }

    private async Task CheckAsync()
    {
        var (enabled, limitC) = ReadSettings(SettingsStore.Load());
        if (!enabled)
        {
            _rule.Reset();
            return;
        }

        var response = await _agent.SendAsync(AgentProtocol.History, TimeSpan.FromSeconds(5), "latest", _stop.Token);
        var report = response.Ok && response.Data is { } data ? data.Deserialize<HistoryReport>(AgentProtocol.Json) : null;
        var cpu = report?.Samples is [.., var newest] && DateTimeOffset.Now - newest.At < TimeSpan.FromSeconds(15)
            ? newest.CpuTemperatureC
            : null;

        if (_rule.Add(cpu, limitC, DateTimeOffset.Now))
        {
            Fired?.Invoke(
                $"The CPU has been above {limitC} °C for over a minute (now {cpu:0} °C). " +
                "Close heavy apps or turn on Cooler Boost.");
        }
    }

    // The token source is left to the finalizer: the loop may still be reading its token.
    public void Dispose() => _stop.Cancel();
}
