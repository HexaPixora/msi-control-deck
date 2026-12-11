using System.Text.Json;
using ControlDeck.Core.Firmware;

namespace ControlDeck.Agent;

/// <summary>
/// The automatic Cooler Boost settings. They belong to the machine, not to one
/// Windows user, and the agent must know them with no one signed in, so they
/// live in a small file under ProgramData.
/// </summary>
public sealed class AutoBoostStore(ILogger<AutoBoostStore> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ControlDeck", $"auto-boost{Suffix}.json");

    // A test agent on another pipe keeps its own file.
    private static string Suffix =>
        Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "";

    private readonly Lock _gate = new();
    private AutoBoostSettings? _current;

    public AutoBoostSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current ??= Load();
            }
        }
    }

    /// <summary>Returns null when saved, otherwise what is wrong with the settings.</summary>
    public string? Save(AutoBoostSettings settings)
    {
        if (settings.Problem() is { } problem)
        {
            return problem;
        }

        lock (_gate)
        {
            _current = settings;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Json));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still applied for this run; it will be back to the saved value after a restart.
                logger.LogWarning("Automatic Cooler Boost settings not saved: {Message}", ex.Message);
            }
        }

        return null;
    }

    public static AutoBoostSettings? Parse(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<AutoBoostSettings>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private AutoBoostSettings Load()
    {
        try
        {
            var loaded = Parse(File.ReadAllText(FilePath));
            if (loaded is not null && loaded.Problem() is null)
            {
                return loaded;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No file yet.
        }

        return AutoBoostSettings.Default;
    }
}
