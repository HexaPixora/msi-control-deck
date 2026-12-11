using System.Text.Json;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;

namespace ControlDeck.App;

/// <summary>Reads the settings the agent reports and runs planned steps. Shared by Game Mode and the power source switch.</summary>
internal static class AgentSteps
{
    public static async Task<MachineState?> ReadStateAsync(AgentClient agent)
    {
        var response = await agent.SendAsync(AgentProtocol.Status, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        if (!response.Ok || response.Data is null)
        {
            return null;
        }

        try
        {
            return response.Data.Value.Deserialize<StatusReport>(AgentProtocol.Json) is { } status ? MachineState.From(status) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Runs the steps in order and returns a note for each one that did not take.</summary>
    public static async Task<List<string>> RunAsync(AgentClient agent, IReadOnlyList<AgentStep> steps)
    {
        var notes = new List<string>();
        foreach (var step in steps)
        {
            var response = await agent.SendAsync(step.Command, TimeSpan.FromSeconds(20), step.Arg).ConfigureAwait(false);
            if (!response.Ok)
            {
                notes.Add($"{step.Command}: {response.Error}");
            }
            else if (response.Data is { ValueKind: JsonValueKind.Object } data &&
                     data.TryGetProperty("applied", out var applied) && applied.ValueKind == JsonValueKind.False)
            {
                notes.Add(Message(data) ?? $"{step.Command} was not applied.");
            }
        }

        return notes;
    }

    public static string? Message(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
            ? m.GetString()
            : null;
}
