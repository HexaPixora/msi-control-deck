using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;

namespace ControlDeck.App;

/// <summary>
/// Lets a second start of the app pass on what it was asked for to the copy
/// that already runs. Only the same Windows user can connect, and only a
/// request that <see cref="AppRequest.Parse"/> knows gets through.
/// </summary>
internal sealed class AppRequests : IDisposable
{
    /// <summary>One per agent pipe, so a test pair can run beside the real one.</summary>
    private static readonly string PipeName = $"ControlDeck.App.{AgentProtocol.PipeName}";

    private readonly CancellationTokenSource _stop = new();

    /// <summary>Raised on a worker thread.</summary>
    public event Action<AppRequest>? Came;

    public void Listen() => _ = Task.Run(ListenAsync);

    public static void Send(AppRequest request)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);

            // The user just clicked this copy, so Windows lets it hand the front of the screen to the other.
            AllowSetForegroundWindow(-1);
            pipe.Write(Encoding.ASCII.GetBytes(request + "\n"));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            // The running copy is just closing or not answering.
        }
    }

    // The token source is left to the finalizer: the loop may still be reading its token.
    public void Dispose() => _stop.Cancel();

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(2));
                var buffer = new byte[AppRequest.MaxLength + 1];
                var length = await pipe.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
                if (AppRequest.Parse(Encoding.ASCII.GetString(buffer, 0, length).TrimEnd('\n')) is { } request)
                {
                    Came?.Invoke(request);
                }
            }
            catch (OperationCanceledException)
            {
                // Closing, or a client that sent nothing.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int process);
}
