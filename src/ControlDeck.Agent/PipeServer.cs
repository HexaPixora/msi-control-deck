using System.IO.Pipes;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// Answers the tray app over a local named pipe. Every command in this
/// version is read-only.
/// </summary>
public sealed class PipeServer(FirmwareMonitor firmware, SystemInspector inspector, ILogger<PipeServer> logger)
    : BackgroundService
{
    private const int MaxClients = 8;
    private static readonly string Version =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Listening on pipe {Pipe}.", AgentProtocol.PipeName);
        var listeners = Enumerable.Range(0, MaxClients).Select(_ => ListenAsync(stoppingToken));
        await Task.WhenAll(listeners);
    }

    private async Task ListenAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = CreatePipe();
                await pipe.WaitForConnectionAsync(stoppingToken);
                await ServeAsync(pipe, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException ex)
            {
                logger.LogDebug("Client disconnected: {Message}", ex.Message);
            }
        }
    }

    private static NamedPipeServerStream CreatePipe()
    {
        // Local, signed-in users may connect; nothing remote.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            WindowsIdentity.GetCurrent().User!,
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));

        return NamedPipeServerStreamAcl.Create(
            AgentProtocol.PipeName,
            PipeDirection.InOut,
            MaxClients,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            security);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        var utf8 = new UTF8Encoding(false);
        using var reader = new StreamReader(pipe, utf8, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true };

        while (await reader.ReadLineAsync(stoppingToken) is { } line)
        {
            var response = Handle(line);
            await writer.WriteLineAsync(JsonSerializer.Serialize(response, AgentProtocol.Json).AsMemory(), stoppingToken);
        }
    }

    private AgentResponse Handle(string line)
    {
        AgentRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<AgentRequest>(line, AgentProtocol.Json);
        }
        catch (JsonException)
        {
            return AgentResponse.Failure("", "malformed request");
        }

        if (request is null || !AgentProtocol.Commands.Contains(request.Command))
        {
            return AgentResponse.Failure(request?.Id ?? "", "unknown command");
        }

        try
        {
            return request.Command switch
            {
                AgentProtocol.Status => AgentResponse.Success(request.Id, BuildStatus()),
                AgentProtocol.Apps => AgentResponse.Success(request.Id, BuildApps()),
                AgentProtocol.Services => AgentResponse.Success(request.Id, inspector.SampleRunningServices()),
                _ => AgentResponse.Failure(request.Id, "unknown command"),
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command {Command} failed.", request.Command);
            return AgentResponse.Failure(request.Id, ex.Message);
        }
    }

    private StatusReport BuildStatus() => new(
        firmware.Latest,
        inspector.SampleMemory(),
        System.Diagnostics.Process.GetProcesses().Length,
        Version,
        SystemInspector.IsElevated());

    private IReadOnlyList<AppInfo> BuildApps() => AppGrouper.Group(
        inspector.SampleProcesses(),
        inspector.SampleRunningServices(),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        alsoProtectedPaths: [Environment.ProcessPath ?? ""]);
}
