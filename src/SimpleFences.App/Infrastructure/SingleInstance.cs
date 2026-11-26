using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using SimpleFences.Core.Diagnostics;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// One running app per user session (Local\ mutex). Later launches forward their command through a
/// named pipe that only the same user can open (PipeOptions.CurrentUserOnly) and then exit.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const int MaxMessageLength = 32 * 1024; // the converter receives file paths
    private readonly Mutex _mutex;
    private CancellationTokenSource? _cts;
    private Task? _server;

    public SingleInstance(string id)
    {
        _mutex = new Mutex(initiallyOwned: true, $"Local\\{id}", out bool createdNew);
        IsFirstInstance = createdNew;
        PipeName = PipeNameFor(id);
    }

    public bool IsFirstInstance { get; }

    public string PipeName { get; }

    public static string PipeNameFor(string id) => $"{id}.{Environment.UserName}.{Process.GetCurrentProcess().SessionId}";

    public static bool TrySend(string pipeName, string message, TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)timeout.TotalMilliseconds);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(message);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not reach the running instance.", ex);
            return false;
        }
    }

    /// <summary>Listens for messages; <paramref name="onMessage"/> is called on a background thread.</summary>
    public void StartServer(Action<string> onMessage)
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _server = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var reader = new StreamReader(server);
                    // One line; a single read may return only part of it (file lists for the converter are long).
                    var buffer = new char[MaxMessageLength];
                    int total = 0;
                    while (total < buffer.Length)
                    {
                        int read = await reader.ReadAsync(buffer.AsMemory(total), token).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        total += read;
                        if (Array.IndexOf(buffer, '\n', total - read, read) >= 0)
                        {
                            break;
                        }
                    }

                    string message = new string(buffer, 0, total).Split('\n')[0].Trim();
                    if (message.Length > 0)
                    {
                        onMessage(message);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn("Single-instance pipe error.", ex);
                    await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }, token);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try
        {
            _server?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // Cancellation.
        }

        _cts?.Dispose();
        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned by this thread; the handle is closed below anyway.
            }
        }

        _mutex.Dispose();
    }
}
