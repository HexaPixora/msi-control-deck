using System.Text.Json;
using ControlDeck.Core.Device;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>What became of a request to stop an app or service.</summary>
internal sealed record StopAnswer(bool Stopped, bool NeedsForce, string Message, IReadOnlyList<string> Failures);

/// <summary>Where the native window gets its data: the background service, or made-up data with "--sample".</summary>
/// <param name="sample">Answers in place of the background service.</param>
/// <param name="keeps">False for a window opened only to look at: changed settings last until it closes.</param>
internal sealed class DeckSource(SampleAgent? sample = null, bool keeps = true)
{
    private readonly AgentClient _agent = new();
    private JsonElement? _unsaved;

    public bool IsSample => sample is not null;

    /// <summary>The real window of the tray app, not one opened to look at.</summary>
    public bool Keeps => keeps && !IsSample;

    private JsonElement Root => _unsaved ?? (IsSample ? Parse("{}") : SettingsStore.Load());

    public PanelSettings Settings() => PanelSettings.Parse(Root);

    /// <summary>Changes the saved settings. False when the file could not be written.</summary>
    public bool Change(Func<JsonElement, string> edit)
    {
        var text = edit(Root);
        if (Keeps)
        {
            return SettingsStore.Save(text);
        }

        _unsaved = Parse(text);
        return true;
    }

    /// <summary>Asks for a report. The error is null when it came.</summary>
    public async Task<(T? Data, string? Error)> AskAsync<T>(string command, string? arg = null, int seconds = 15)
        where T : class
    {
        var answer = await SendAsync(command, arg, seconds);
        if (!answer.Ok || answer.Data is not { } data)
        {
            return (null, answer.Error ?? "the background service sent an empty answer");
        }

        try
        {
            return data.Deserialize<T>(AgentProtocol.Json) is { } report ? (report, null) : (null, "the background service sent an empty answer");
        }
        catch (JsonException)
        {
            return (null, "the background service sent an answer this version cannot read");
        }
    }

    /// <summary>Runs the steps in order and stops at the first that does not take. Returns what went wrong, or null.</summary>
    public async Task<string?> RunAsync(IReadOnlyList<AgentStep> steps)
    {
        foreach (var step in steps)
        {
            var answer = await SendAsync(step.Command, step.Arg, 30);
            if (!answer.Ok)
            {
                return answer.Error ?? "The change was refused.";
            }

            if (answer.Data is { ValueKind: JsonValueKind.Object } data && data.TryGetProperty("applied", out var applied) && applied.ValueKind == JsonValueKind.False)
            {
                return AgentSteps.Message(data) ?? "The change was not applied.";
            }
        }

        return null;
    }

    /// <summary>Asks an app to close. What is still open afterwards is ended only with <paramref name="force"/>.</summary>
    public async Task<StopAnswer> StopAppAsync(string key, bool force)
    {
        var outcome = IsSample
            ? new StopOutcome(true, sample!.Answer(AgentProtocol.StopApp, key).Data, null)
            : await AppCloser.StopAsync(_agent, key, force);
        return Outcome(outcome.Ok, outcome.Data is null ? null : JsonSerializer.SerializeToElement(outcome.Data, AgentProtocol.Json), outcome.Error);
    }

    public async Task<StopAnswer> StopServiceAsync(string name)
    {
        // Stopping a service can take up to its 15 second timeout.
        var answer = await SendAsync(AgentProtocol.StopService, name, 30);
        return Outcome(answer.Ok, answer.Data, answer.Error);
    }

    /// <summary>The screens in use. The background service cannot see them.</summary>
    public async Task<IReadOnlyList<ScreenDetails>> ScreensAsync() => IsSample
        ? [new ScreenDetails("Built-in screen", 1920, 1080, 144)]
        : [.. (await Task.Run(DisplayReader.Read)).Select(d => new ScreenDetails(d.Name, d.Width, d.Height, d.RefreshHz))];

    public Task<(DeviceInfoReport? Data, string? Error)> DeviceAsync() => AskAsync<DeviceInfoReport>(AgentProtocol.DeviceInfo, seconds: 40);

    private static StopAnswer Outcome(bool ok, JsonElement? data, string? error)
    {
        if (!ok || data is not { ValueKind: JsonValueKind.Object } answer)
        {
            return new StopAnswer(false, false, error ?? "The background service did not answer.", []);
        }

        bool Flag(string name) => answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        IReadOnlyList<string> failures = answer.TryGetProperty("failures", out var list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Select(f => f.GetString() ?? "")]
            : [];
        return new StopAnswer(Flag("stopped"), Flag("needsForce"), AgentSteps.Message(answer) ?? "", failures);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private Task<AgentResponse> SendAsync(string command, string? arg, int seconds) =>
        sample is not null ? Task.FromResult(sample.Answer(command, arg)) : _agent.SendAsync(command, TimeSpan.FromSeconds(seconds), arg);
}
