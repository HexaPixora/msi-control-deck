using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ControlDeck.Core.Ipc;

/// <summary>
/// Wire format between the tray app and the agent: one JSON object per line
/// over a local named pipe. The command list is fixed; there is no way to pass
/// a raw firmware address through this protocol.
/// </summary>
public static class AgentProtocol
{
    public const string PipeName = "ControlDeck.Agent.v1";

    public const string Status = "status";
    public const string Apps = "apps";
    public const string Services = "services";

    public static readonly IReadOnlySet<string> Commands =
        new HashSet<string>(StringComparer.Ordinal) { Status, Apps, Services };

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}

public sealed record AgentRequest(string Id, string Command);

public sealed record AgentResponse(string Id, bool Ok, JsonElement? Data, string? Error)
{
    public static AgentResponse Success(string id, object data) =>
        new(id, true, JsonSerializer.SerializeToElement(data, AgentProtocol.Json), null);

    public static AgentResponse Failure(string id, string error) => new(id, false, null, error);
}

/// <summary>Client side: one short-lived connection per request.</summary>
public sealed class AgentClient(string pipeName = AgentProtocol.PipeName)
{
    public async Task<AgentResponse> SendAsync(string command, TimeSpan timeout, CancellationToken cancellation = default)
    {
        var id = Guid.NewGuid().ToString("N");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);

        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token);

            var utf8 = new UTF8Encoding(false);
            await using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, utf8, leaveOpen: true);

            await writer.WriteLineAsync(JsonSerializer.Serialize(new AgentRequest(id, command), AgentProtocol.Json).AsMemory(), limit.Token);
            var line = await reader.ReadLineAsync(limit.Token);

            return line is null
                ? AgentResponse.Failure(id, "agent closed the connection")
                : JsonSerializer.Deserialize<AgentResponse>(line, AgentProtocol.Json)
                  ?? AgentResponse.Failure(id, "agent sent an empty reply");
        }
        catch (OperationCanceledException)
        {
            return AgentResponse.Failure(id, "agent is not running or did not answer in time");
        }
        catch (IOException ex)
        {
            return AgentResponse.Failure(id, $"agent connection failed: {ex.Message}");
        }
    }
}
