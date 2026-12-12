namespace ControlDeck.Core.GameMode;

/// <summary>
/// The name shown for a game: the product name inside its .exe ("Red Dead
/// Redemption 2"), else its description, else the folder it is installed in.
/// Null when none of them says more than the file name.
/// </summary>
public static class GameTitle
{
    private const int MaxLength = 60;

    // What a game engine or launcher leaves in the .exe when the studio filled in nothing.
    private static readonly string[] Generic =
    [
        "bootstrappackagedgame", "unreal engine", "ue4game", "unrealgame", "unity", "unityplayer", "unity player", "game", "application", "launcher", "godot engine",
    ];

    // Folders that hold programs or parts of a game, not a game's own name.
    private static readonly string[] PlainFolders =
    [
        "bin", "binaries", "binary", "win64", "win32", "wingdk", "x64", "x86", "x86_64", "retail", "release", "shipping", "game", "system", "dist",
        "games", "common", "steamapps", "program files", "program files (x86)", "epic games", "downloads", "desktop", "documents",
    ];

    public static string? Choose(string? productName, string? description, string exePath)
    {
        var exe = Path.GetFileNameWithoutExtension(exePath);
        return Usable(productName, exe) ?? Usable(description, exe) ?? FromFolder(exePath);
    }

    private static string? Usable(string? text, string exe)
    {
        // Some studios pad the text or add trademark signs.
        var name = text?.Replace("\0", "").Replace("®", "").Replace("™", "").Trim();
        return string.IsNullOrEmpty(name) || name.Length > MaxLength || Generic.Contains(name.ToLowerInvariant()) ||
               string.Equals(name, exe + ".exe", StringComparison.OrdinalIgnoreCase)
            ? null
            : name;
    }

    private static string? FromFolder(string exePath)
    {
        var parts = exePath.Split('\\', '/');
        // Without the drive and the file name, from the inside out.
        for (var i = parts.Length - 2; i > 0; i--)
        {
            var folder = parts[i].Trim();
            if (PlainFolders.Contains(folder.ToLowerInvariant()))
            {
                // Above a folder that holds many programs there is no game name left to find.
                if (folder.ToLowerInvariant() is "games" or "common" or "downloads" or "desktop" or "documents" or "program files" or "program files (x86)")
                {
                    return null;
                }

                continue;
            }

            return folder.Length is > 1 and <= MaxLength ? folder : null;
        }

        return null;
    }
}
