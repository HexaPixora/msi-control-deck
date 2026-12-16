using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ControlDeck.Core.GameMode;

namespace ControlDeck.Core.Panel;

/// <summary>
/// Changes one value in settings.json and leaves everything else as it was, so
/// older versions can still read the file.
/// </summary>
public static class SettingsEdit
{
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The whole settings text with one value set. Missing or damaged objects on the way are created.</summary>
    public static string Set(JsonElement root, JsonNode? value, params string[] path)
    {
        var settings = Copy(root);
        var parent = settings;
        foreach (var name in path[..^1])
        {
            if (parent[name] is not JsonObject child)
            {
                parent[name] = child = [];
            }

            parent = child;
        }

        parent[path[^1]] = value;
        return settings.ToJsonString(Plain);
    }

    public static string AddProfile(JsonElement root, GameProfile profile)
    {
        var settings = Copy(root);
        if (settings["profiles"] is not JsonArray list)
        {
            settings["profiles"] = list = [];
        }

        list.Add(new JsonObject { ["id"] = profile.Id, ["name"] = profile.Name, ["mode"] = profile.Mode, ["cooling"] = profile.Cooling, ["cpu"] = profile.Cpu });
        return settings.ToJsonString(Plain);
    }

    public static string RemoveProfile(JsonElement root, string id)
    {
        var settings = Copy(root);
        if (settings["profiles"] is JsonArray list)
        {
            foreach (var item in list.Where(p => p is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var own) && own == id).ToArray())
            {
                list.Remove(item);
            }
        }

        (settings["shortcuts"] as JsonObject)?.Remove(ShortcutAction.ForProfile(id));

        return settings.ToJsonString(Plain);
    }

    /// <summary>Everything under UI Controls as it was at first: what is not written has its default.</summary>
    public static string ResetLook(JsonElement root)
    {
        var settings = Copy(root);
        foreach (var name in new[] { "look", "theme", "windowsAccent", "showMemory" })
        {
            settings.Remove(name);
        }

        return settings.ToJsonString(Plain);
    }

    /// <summary>Saves the keys for an action, or takes them away with null.</summary>
    public static string SetShortcut(JsonElement root, string action, Shortcut? keys) =>
        Set(root, keys is null ? null : JsonValue.Create(keys.ToString()), "shortcuts", action);

    public static string SetCloseApps(JsonElement root, IEnumerable<CloseAppEntry> apps) =>
        Set(root, new JsonArray([.. apps.Select(a => new JsonObject { ["key"] = a.Key, ["name"] = a.Name })]), "gameMode", "closeApps");

    private static JsonObject Copy(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object ? JsonNode.Parse(root.GetRawText())!.AsObject() : [];
}
