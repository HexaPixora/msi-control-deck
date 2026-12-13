using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace ControlDeck.App;

/// <summary>
/// The panel's settings, one small JSON file per Windows user. The UI owns the
/// shape; the host only reads the values it acts on itself.
/// </summary>
internal static class SettingsStore
{
    private const int MaxLength = 16 * 1024;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlDeck", "settings.json");

    /// <summary>False until the user has changed a setting.</summary>
    public static bool Exists => File.Exists(FilePath);

    public static JsonElement Load()
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document.RootElement.Clone();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Missing or damaged file: fall back to defaults.
        }

        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    public static bool Save(string? json)
    {
        if (json is null || json.Length > MaxLength)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            ControlDeck.Core.Storage.SettingsFile.Write(FilePath, json);
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>"dark", "light" or "system"; dark until the user chooses.</summary>
    public static string Theme =>
        Load().TryGetProperty("theme", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "dark" : "dark";

    /// <summary>Whether the start-with-Windows entry exists. The agent is the one that changes it.</summary>
    public static bool Autostart =>
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "ControlDeck", null) is string;
}
