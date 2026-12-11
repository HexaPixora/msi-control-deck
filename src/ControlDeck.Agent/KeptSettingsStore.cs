using System.Text.Json;
using ControlDeck.Core.Firmware;

namespace ControlDeck.Agent;

/// <summary>
/// The file behind <see cref="KeptChoices"/>: the mode, charge limit and
/// fan curve last chosen in Control Deck, so the agent can put them back after
/// it starts and after sleep. Machine-wide, beside the automatic Cooler Boost settings under
/// ProgramData.
/// </summary>
public sealed class KeptSettingsStore(ILogger<KeptSettingsStore> logger) : IKeptSettingsFile
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ControlDeck", $"kept-settings{Suffix}.json");

    // A test agent on another pipe keeps its own file.
    private static string Suffix =>
        Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "";

    public KeptSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<KeptSettings>(File.ReadAllText(FilePath), Json) ?? KeptSettings.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // No file yet, or a damaged one: nothing is put back.
            return KeptSettings.Empty;
        }
    }

    public void Save(KeptSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still kept for this run.
            logger.LogWarning("Kept settings not saved: {Message}", ex.Message);
        }
    }
}
