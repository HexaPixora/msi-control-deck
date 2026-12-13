using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Performance;
using Microsoft.Win32;

namespace ControlDeck.App;

/// <summary>What the Games page shows for one entry of the list. Title, path and icon are null when the game was not found.</summary>
internal sealed record GameInfo(string Exe, string? Title, string? Path, string? Icon);

/// <summary>A game the user browsed to, and the name to show for it.</summary>
internal sealed record PickedGame(string Path, string Name);

/// <summary>
/// Finds the title and logo of the listed games. The list holds plain file
/// names, so the full path comes from, in this order: where the user picked it
/// or it last ran (games.json), a copy running now, and the games Windows
/// itself has noted (Game Bar's list and the per-app graphics settings). Only
/// reads; nothing is looked up online.
/// </summary>
internal static class GameLibrary
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlDeck", "games.json");

    private static readonly Lock Gate = new();
    private static Dictionary<string, string>? _paths;

    public static IReadOnlyList<GameInfo> Describe(string? namesJson)
    {
        var names = GameList.Parse(namesJson) ?? [];
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        lock (Gate)
        {
            foreach (var (name, path) in Paths())
            {
                Add(name, path);
            }
        }

        if (names.Any(n => !found.ContainsKey(n)))
        {
            var running = GameModeService.FindRunning(names.Where(n => !found.ContainsKey(n)).ToArray());
            foreach (var path in running.Values)
            {
                Remember(path);
            }

            foreach (var path in running.Values.Concat(KnownToWindows()))
            {
                if (path is not null && GameModeSettings.IsExecutablePath(path))
                {
                    Add(GameList.Normalize(Path.GetFileName(path)), path);
                }
            }
        }

        return names.Select(name => found.TryGetValue(name, out var path)
            ? new GameInfo(name, TitleOf(path), path, ExecutableIcons.GetDataUrl(path, 64))
            : new GameInfo(name, null, null, null)).ToArray();

        void Add(string name, string path)
        {
            if (!found.ContainsKey(name) && names.Contains(name) && File.Exists(path))
            {
                found[name] = path;
            }
        }
    }

    /// <summary>Lets the user browse to a game; null when cancelled.</summary>
    public static PickedGame? Pick(System.Windows.Window owner)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a game",
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
            DereferenceLinks = true,
        };

        if (dialog.ShowDialog(owner) != true || !GameModeSettings.IsExecutablePath(dialog.FileName))
        {
            return null;
        }

        var path = dialog.FileName;
        string? description = null;
        try
        {
            description = FileVersionInfo.GetVersionInfo(path).FileDescription;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable version information: the file name is used instead.
        }

        return new PickedGame(path, string.IsNullOrWhiteSpace(description) ? Path.GetFileNameWithoutExtension(path) : description.Trim());
    }

    /// <summary>Notes where a game is, from the file the user picked or the copy that just ran.</summary>
    public static void Remember(string? path)
    {
        if (path is null || !GameModeSettings.IsExecutablePath(path))
        {
            return;
        }

        lock (Gate)
        {
            var paths = Paths();
            var name = GameList.Normalize(Path.GetFileName(path));
            if (paths.TryGetValue(name, out var known) && string.Equals(known, path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            paths[name] = path;
            try
            {
                ControlDeck.Core.Storage.SettingsFile.Write(FilePath, JsonSerializer.Serialize(paths, AgentProtocol.Json));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Game path not saved: {ex.Message}"); // Still known for this run.
            }
        }
    }

    public static string? TitleOf(string path)
    {
        string? product = null;
        string? description = null;
        try
        {
            var version = FileVersionInfo.GetVersionInfo(path);
            (product, description) = (version.ProductName, version.FileDescription);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Unreadable version information: the folder name is tried instead.
        }

        return GameTitle.Choose(product, description, path);
    }

    private static Dictionary<string, string> Paths()
    {
        if (_paths is null)
        {
            try
            {
                _paths = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath), AgentProtocol.Json);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // No file yet, or a damaged one.
            }
        }

        return _paths ??= [];
    }

    private static List<string?> KnownToWindows()
    {
        var paths = new List<string?>();
        try
        {
            using var games = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (var child in games?.GetSubKeyNames() ?? [])
            {
                using var game = games!.OpenSubKey(child);
                paths.Add(game?.GetValue("MatchedExeFullPath") as string);
            }

            using var graphics = Registry.CurrentUser.OpenSubKey(GpuPreference.KeyPath);
            paths.AddRange(graphics?.GetValueNames() ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Those games keep their file name.
        }

        return paths;
    }
}
