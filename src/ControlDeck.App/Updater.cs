using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using ControlDeck.Core.Updates;

namespace ControlDeck.App;

internal sealed record UpdateStatus(string Current, string? Latest, bool Available, string? Notes, string? Error);

internal sealed record UpdateInstallResult(bool Started, string Message);

/// <summary>
/// Checks the project's GitHub releases for a newer setup file, downloads it,
/// checks its SHA-256 against the one GitHub recorded, and starts it. Windows
/// asks for Administrator approval at that point; the setup then replaces the
/// app and opens it again. Runs as the signed-in user, never as the service.
/// </summary>
internal sealed class Updater
{
    private static readonly HttpClient Http = CreateClient(follows: true);
    private static readonly HttpClient Pages = CreateClient(follows: false);

    /// <summary>The name people see. Folders, the service and the files keep the short one.</summary>
    public const string AppName = "Control Deck for MSI";

    public static readonly string ProjectPage = $"https://github.com/{UpdateFeed.Repository}";

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlDeck", "updates");

    public async Task<UpdateStatus> CheckAsync()
    {
        // Most checks end here. The details below are limited, and only needed for a newer version.
        var latest = await LatestAsync();
        if (latest is not null && !UpdateFeed.IsNewer(latest, CurrentVersion))
        {
            return new UpdateStatus(CurrentVersion, latest, false, null, null);
        }

        var (info, error) = await FetchAsync();
        if (info is null)
        {
            // Refused for now, but the new version is there; its setup file is added a few minutes after the release.
            return latest is not null && await IsThereAsync(UpdateFeed.SetupUrl(latest))
                ? new UpdateStatus(CurrentVersion, latest, true, null, null)
                : new UpdateStatus(CurrentVersion, null, false, null, error);
        }

        return new UpdateStatus(CurrentVersion, info.Version, UpdateFeed.IsNewer(info.Version, CurrentVersion), info.Notes, null);
    }

    /// <param name="progress">Told how much of the file is here, 0 to 1, at most once for each percent.</param>
    public async Task<UpdateInstallResult> InstallAsync(IProgress<double>? progress = null)
    {
        var (info, error) = await FetchAsync();
        if (info is null)
        {
            return new UpdateInstallResult(false, error ?? "No update was found.");
        }

        if (!UpdateFeed.IsNewer(info.Version, CurrentVersion))
        {
            return new UpdateInstallResult(false, "This is already the newest version.");
        }

        string file;
        try
        {
            file = await DownloadAsync(info, progress);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidDataException or UnauthorizedAccessException)
        {
            return new UpdateInstallResult(false, $"The download failed: {ex.Message}");
        }

        try
        {
            // /SILENT shows only a progress window. The setup stops this app, replaces the files and opens it again.
            Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true, Verb = "runas" });
            return new UpdateInstallResult(true, $"Installing {info.Version}. The app will reopen when it is done.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new UpdateInstallResult(false, "The update was not installed: the Windows approval prompt was declined.");
        }
        catch (Win32Exception ex)
        {
            return new UpdateInstallResult(false, $"The setup could not be started: {ex.Message}");
        }
    }

    /// <summary>The newest version, or null when that could not be seen.</summary>
    private static async Task<string?> LatestAsync()
    {
        try
        {
            using var response = await Pages.SendAsync(new HttpRequestMessage(HttpMethod.Head, UpdateFeed.LatestPageUrl));
            return UpdateFeed.VersionAt(response.Headers.Location?.OriginalString);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    private static async Task<bool> IsThereAsync(string url)
    {
        try
        {
            using var response = await Pages.SendAsync(new HttpRequestMessage(HttpMethod.Head, url));
            return response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.Found;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    // The last answer and until when it is used instead of asking again (see UpdateFeed.ReuseFor).
    private static (UpdateInfo? Info, string? Error, DateTimeOffset Until)? _lastAnswer;

    private static async Task<(UpdateInfo? Info, string? Error)> FetchAsync()
    {
        if (_lastAnswer is { } last && DateTimeOffset.Now < last.Until)
        {
            return (last.Info, last.Error);
        }

        var (info, error, limited) = await FetchFromServerAsync();
        _lastAnswer = (info, error, DateTimeOffset.Now + UpdateFeed.ReuseFor(info is not null, limited));
        return (info, error);
    }

    private static async Task<(UpdateInfo? Info, string? Error, bool Limited)> FetchFromServerAsync()
    {
        try
        {
            using var response = await Http.GetAsync(UpdateFeed.LatestReleaseUrl);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return (null, "No published version was found.", false);
            }

            if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
            {
                return (null, "The update server is limiting checks from this network. Try again in an hour.", true);
            }

            if (!response.IsSuccessStatusCode)
            {
                return (null, $"The update server answered {(int)response.StatusCode}.", false);
            }

            var info = UpdateFeed.Parse(await response.Content.ReadAsStringAsync());
            return info is null ? (null, "The latest release has no setup file this app accepts.", false) : (info, null, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, "The update server could not be reached.", false);
        }
    }

    private static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress)
    {
        Directory.CreateDirectory(Folder);
        foreach (var old in Directory.EnumerateFiles(Folder))
        {
            File.Delete(old);
        }

        var file = Path.Combine(Folder, $"ControlDeckSetup-{info.Version}.exe");
        using (var response = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[81920];
            long total = 0;
            var percent = -1;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                total += read;
                if (total > info.SizeBytes)
                {
                    throw new InvalidDataException("the file is larger than the release says");
                }

                await target.WriteAsync(buffer.AsMemory(0, read));
                if ((int)(total * 100 / info.SizeBytes) is var now && now != percent)
                {
                    percent = now;
                    progress?.Report(now / 100d);
                }
            }
        }

        await using var check = File.OpenRead(file);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(check)).ToLowerInvariant();
        if (hash != info.Sha256)
        {
            check.Close();
            File.Delete(file);
            throw new InvalidDataException("the file does not match the checksum of the release");
        }

        return file;
    }

    /// <param name="follows">Goes on to where an address leads, or only says where that is.</param>
    private static HttpClient CreateClient(bool follows)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = follows }) { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ControlDeck-Updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
