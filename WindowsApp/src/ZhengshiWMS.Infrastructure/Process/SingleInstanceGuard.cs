using System.IO.Pipes;
using System.Text;
using ZhengshiWMS.Core.Configuration;

namespace ZhengshiWMS.Infrastructure.Process;

public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private CancellationTokenSource? _listenerCts;
    private Task? _listenerTask;
    private bool _disposed;

    public bool IsPrimary { get; }

    public event Action? ActivateRequested;

    private SingleInstanceGuard(Mutex mutex, bool isPrimary, string pipeName)
    {
        _mutex = mutex;
        IsPrimary = isPrimary;
        _pipeName = pipeName;
    }

    public static SingleInstanceGuard Acquire(
        string? mutexName = null,
        string? pipeName = null)
    {
        var mName = string.IsNullOrWhiteSpace(mutexName) ? ClientConstants.SingleInstanceMutexName : mutexName;
        var pName = string.IsNullOrWhiteSpace(pipeName) ? ClientConstants.SingleInstancePipeName : pipeName;
        var mutex = new Mutex(initiallyOwned: true, mName, out var createdNew);
        var guard = new SingleInstanceGuard(mutex, createdNew, pName);
        if (createdNew)
        {
            guard.StartPipeListener();
        }
        return guard;
    }

    public bool TrySignalPrimary(int timeoutMs = 1500)
    {
        if (IsPrimary)
        {
            return true;
        }
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            var payload = Encoding.UTF8.GetBytes("ACTIVATE\n");
            client.Write(payload, 0, payload.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void StartPipeListener()
    {
        _listenerCts = new CancellationTokenSource();
        var ct = _listenerCts.Token;
        _listenerTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var buffer = new byte[64];
                    _ = await server.ReadAsync(buffer, ct).ConfigureAwait(false);
                    ActivateRequested?.Invoke();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(250, ct).ConfigureAwait(false);
                }
            }
        }, ct);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        try { _listenerCts?.Cancel(); } catch { }
        try { _listenerTask?.Wait(300); } catch { }
        _listenerCts?.Dispose();

        if (IsPrimary)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}
