using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Updates;

namespace ControlDeck.App.Native;

/// <summary>
/// Whether a newer version is out and what it changes. Asks by itself every
/// hour, after an update and when the window is opened; the Check button asks
/// now. What it found, and what the user was told, is kept in a small file
/// beside the settings.
/// </summary>
internal sealed class Updates
{
    // A test pair on another pipe keeps its own file.
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ControlDeck",
        $"update-check{(Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "")}.json");

    private readonly Updater _updater = new();

    // Short steps, so that a check missed while asleep is soon made up for.
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) };
    private readonly DeckSource _source;
    private UpdateMemory _memory;
    private string? _doing;

    public Updates(DeckSource source)
    {
        _source = source;
        _memory = source.Keeps ? Read() : new UpdateMemory();
        _timer.Tick += (_, _) => CheckWhenDue(opened: false);
    }

    public event Action? Changed;

    public static string Current => Updater.CurrentVersion;

    /// <summary>False for a window opened only to look at: it must not replace the installed app.</summary>
    public bool CanAsk => _source.Keeps || _source.IsSample;

    public string? Newer => _memory.NewerThan(Current);

    public bool Available => Newer is not null;

    /// <summary>What the newer version changes, in the release's words.</summary>
    public IReadOnlyList<string> NewerChanges => Available ? _memory.Check?.Changes ?? [] : [];

    /// <summary>The newer version while the user has to be told, or reminded, about it.</summary>
    public string? ToTell => _memory.ToTell(Current, DateTimeOffset.Now);

    /// <summary>The last check was made with the button, so the user is looking at what it found.</summary>
    public bool AskedByHand { get; private set; }

    /// <summary>Why the last check found nothing out, or null when it went well.</summary>
    public string? Error => _memory.CheckBy(Current)?.Error;

    /// <summary>The last check went well and there is nothing newer.</summary>
    public bool IsNewest => !Available && _memory.CheckBy(Current) is { Error: null };

    public bool IsBusy => _doing is not null;

    /// <summary>An update is being fetched and started.</summary>
    public bool IsInstalling { get; private set; }

    /// <summary>How much of the download is here, 0 to 1; null while nothing is downloading.</summary>
    public double? Progress { get; private set; }

    public string? Note { get; private set; }

    public string Line =>
        Progress is { } done ? $"Downloading the update: {done * 100:0}%"
        : _doing ?? (Newer is { } newer ? $"Version {newer} is available."
        : _memory.CheckBy(Current) is not { } last ? "Not checked yet."
        : last.Error ?? $"You have the newest version. Checked {Ago(last.At)}.");

    /// <summary>Checks when it is time to, now and from here on; the app can stay in the tray for weeks.</summary>
    /// <param name="opened">The user just opened the window.</param>
    public void Start(bool opened = false)
    {
        if (_source.Keeps)
        {
            _timer.Start();
            CheckWhenDue(opened);
        }
    }

    public async Task CheckAsync(bool byHand = false)
    {
        if (IsBusy)
        {
            return;
        }

        AskedByHand = byHand;

        Begin("Checking for a newer version…");
        if (_source.IsSample)
        {
            await Task.Delay(400);
            _memory = _memory with { Check = SampleCheck() };
        }
        else
        {
            var status = await _updater.CheckAsync();
            Remember(_memory.After(new UpdateCheck(status.Latest, status.Error, DateTimeOffset.Now, Current, WhatsNew.FromRelease(status.Notes))));
        }

        End(null);
    }

    public async Task InstallAsync()
    {
        if (IsBusy || !CanAsk)
        {
            return;
        }

        IsInstalling = true;
        Begin("Getting the update…");
        var progress = new Progress<double>(ShowProgress);
        var said = _source.IsSample ? await PretendAsync(progress) : (await _updater.InstallAsync(progress)).Message;
        IsInstalling = false;
        End(said);
    }

    /// <summary>The user knows about this version now.</summary>
    public void Told(string version) => Remember(_memory with { Told = version, ToldAt = DateTimeOffset.Now });

    /// <summary>
    /// What changed since the user last looked, and from then on seen. Empty on
    /// a new installation: there is nothing it could be new to.
    /// </summary>
    public IReadOnlyList<VersionNotes> TakeUnseen()
    {
        if (!_source.Keeps || _memory.Seen == Current)
        {
            return [];
        }

        var isNewHere = _memory.Seen is null && !SettingsStore.Exists;
        var unseen = isNewHere ? [] : WhatsNew.Since(_memory.Seen, Current);
        Remember(_memory with { Seen = Current });
        return unseen;
    }

    private static UpdateCheck SampleCheck() => new("99.0.0", null, DateTimeOffset.Now, Current,
    [
        "The first made-up change, to show where the list goes.",
        "A second one that is a little longer, so it can be seen how a line that does not fit in the card continues on the next one.",
    ]);

    private static async Task<string> PretendAsync(IProgress<double> progress)
    {
        for (var part = 0; part <= 20; part++)
        {
            progress.Report(part / 20d);
            await Task.Delay(120);
        }

        return "This is sample data. Nothing was installed.";
    }

    private void CheckWhenDue(bool opened)
    {
        if (_memory.IsDue(Current, DateTimeOffset.Now, opened))
        {
            _ = CheckAsync();
        }
        else if (!IsBusy)
        {
            AskedByHand = false;
            Changed?.Invoke(); // A version found earlier may still have to be told.
        }
    }

    private void ShowProgress(double done)
    {
        // The last report can arrive after the end.
        if (IsBusy)
        {
            Progress = done < 1 ? done : null;
            _doing = done < 1 ? _doing : "Checking the file…";
            Changed?.Invoke();
        }
    }

    private void Begin(string doing)
    {
        (_doing, Note) = (doing, null);
        Changed?.Invoke();
    }

    private void End(string? note)
    {
        (_doing, Progress, Note) = (null, null, note);
        Changed?.Invoke();
    }

    private void Remember(UpdateMemory memory)
    {
        _memory = memory;
        if (!_source.Keeps)
        {
            return;
        }

        try
        {
            ControlDeck.Core.Storage.SettingsFile.Write(FilePath, JsonSerializer.Serialize(memory, AgentProtocol.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still known until the app closes.
        }
    }

    private static string Ago(DateTimeOffset at)
    {
        var hours = (int)Math.Max(0, (DateTimeOffset.Now - at).TotalHours);
        return hours < 1 ? "just now" : hours < 24 ? $"{hours} h ago" : hours < 48 ? "yesterday" : $"{hours / 24} days ago";
    }

    private static UpdateMemory Read()
    {
        try
        {
            return JsonSerializer.Deserialize<UpdateMemory>(File.ReadAllText(FilePath), AgentProtocol.Json) ?? new UpdateMemory();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new UpdateMemory(); // Never checked, or a damaged file: it is asked again.
        }
    }
}
