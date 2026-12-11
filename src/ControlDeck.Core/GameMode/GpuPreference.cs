namespace ControlDeck.Core.GameMode;

/// <summary>
/// The per-app graphics choice Windows keeps under
/// HKCU\Software\Microsoft\DirectX\UserGpuPreferences: one string value per
/// executable path, such as "GpuPreference=2;". 2 means "High performance",
/// the discrete GPU. The same string can hold other settings
/// (for example "SwapEffectUpgradeEnable=1;"), which are kept as they are.
/// </summary>
public static class GpuPreference
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string Name = "GpuPreference";
    public const int HighPerformance = 2;

    /// <summary>Returns the value to write, or null when the existing value already asks for the discrete GPU.</summary>
    public static string? WithHighPerformance(string? existing)
    {
        var parts = (existing ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var wanted = $"{Name}={HighPerformance}";
        var index = parts.FindIndex(p => p.Split('=', 2)[0].Trim().Equals(Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (parts[index].Replace(" ", "", StringComparison.Ordinal).Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            parts[index] = wanted;
        }
        else
        {
            parts.Insert(0, wanted);
        }

        return string.Concat(parts.Select(p => p + ";"));
    }
}
