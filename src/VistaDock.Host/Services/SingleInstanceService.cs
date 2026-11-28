using System.IO.Pipes;
using VistaDock.Core.Diagnostics;

namespace VistaDock.Host.Services;

/// <summary>
/// Ensures only one VistaDock instance runs per user session and forwards activation commands
/// (e.g. "open-settings", "show-dock") via local named pipe.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\VistaDock_SingleInstance_Mutex_v1";
    private const string PipeName = "VistaDock_ControlPipe_v1";

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();

    public bool IsPrimaryInstance { get; }
    public event Action<string>? CommandReceived;

    public SingleInstanceService(LocalLogger logger)
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        IsPrimaryInstance = createdNew;
        if (IsPrimaryInstance)
        {
            _ = ListenLoopAsync(logger, _cts.Token);
        }
    }

    public static void SignalExistingInstance(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1200);
            using var writer = new StreamWriter(client);
            writer.WriteLine(command);
            writer.Flush();
        }
        catch
        {
        }
    }

    private async Task ListenLoopAsync(LocalLogger logger, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server);
                var line = await reader.ReadLineAsync(ct);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    CommandReceived?.Invoke(line.Trim());
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.Warn($"SingleInstance pipe listener error: {ex.Message}");
                await Task.Delay(250, ct);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        if (IsPrimaryInstance)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}
