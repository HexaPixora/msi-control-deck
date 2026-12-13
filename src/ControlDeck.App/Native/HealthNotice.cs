using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Storage;

namespace ControlDeck.App.Native;

/// <summary>
/// Looks at the drives and the battery a few times a day and tells the user
/// when one needs attention. Uses the same two reports as Home: Windows' own
/// verdict on the drives, their free space, and the battery's capacity.
/// </summary>
internal sealed class HealthNotice
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    // A test pair on another pipe keeps its own file.
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ControlDeck",
        $"health-notices{(Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "")}.json");

    private readonly NativeWindow _deck;
    private readonly Notices _notices;
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    public HealthNotice(NativeWindow deck, Notices notices)
    {
        (_deck, _notices) = (deck, notices);

        // Short steps, so that time asleep counts too and a bad moment is soon tried again.
        // The first comes when the laptop has calmed down after signing in.
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(10) };
        timer.Tick += (_, _) => _ = CheckWhenDueAsync();
        timer.Start();
    }

    internal async Task CheckWhenDueAsync()
    {
        var now = DateTimeOffset.Now;
        if ((now - _last).Duration() < Every || Notices.IsBadMoment(_deck.GameMode))
        {
            return;
        }

        _last = now;
        var wanted = _deck.Source.Settings().Notices;
        var memory = Read();
        if (wanted.Drive && await _deck.Source.DeviceAsync() is { Data: { } device })
        {
            Tell(HealthIssues.Drives(device), _notices.Drive);
        }

        if (wanted.Battery && await _deck.Source.AskAsync<StatusReport>(AgentProtocol.Status) is { Data: { } status })
        {
            Tell(HealthIssues.Battery(status.Battery), _notices.Battery);
        }

        void Tell(IReadOnlyList<HealthIssue> issues, Func<NoticeText, bool> show)
        {
            if (memory.Due(issues, now) is { Count: > 0 } due)
            {
                show(NoticeText.Health(due));
                memory = memory.With(due, now);
                Write(memory);
            }
        }
    }

    private static HealthMemory Read()
    {
        try
        {
            return JsonSerializer.Deserialize<HealthMemory>(File.ReadAllText(FilePath), AgentProtocol.Json) is { Told: not null } memory ? memory : HealthMemory.Empty;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return HealthMemory.Empty; // No file yet, or a damaged one.
        }
    }

    private static void Write(HealthMemory memory)
    {
        try
        {
            SettingsFile.Write(FilePath, JsonSerializer.Serialize(memory, AgentProtocol.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PanelLog.Write($"What was told about the drives and battery could not be saved: {ex.Message}");
        }
    }
}
