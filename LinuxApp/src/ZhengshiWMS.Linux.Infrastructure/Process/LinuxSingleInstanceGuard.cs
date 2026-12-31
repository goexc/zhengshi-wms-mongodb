using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ZhengshiWMS.Linux.Infrastructure.Configuration;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Infrastructure.Process;

/// <summary>
/// Linux 单实例守护（排他锁文件 + Unix Domain Socket 唤醒前置主窗口），兼容 Windows 单元测试。
/// </summary>
public sealed class LinuxSingleInstanceGuard : IDisposable
{
    private readonly FileStream? _lockStream;
    private readonly string _socketPath;
    private Socket? _listenerSocket;
    private CancellationTokenSource? _listenerCts;
    private Task? _listenerTask;
    private bool _disposed;

    public bool IsPrimary { get; }
    public string SocketPath => _socketPath;

    public event Action? ActivateRequested;

    private LinuxSingleInstanceGuard(FileStream? lockStream, bool isPrimary, string socketPath)
    {
        _lockStream = lockStream;
        IsPrimary = isPrimary;
        _socketPath = socketPath;
    }

    public static LinuxSingleInstanceGuard Acquire(string? runtimeDirectory = null)
    {
        var dir = string.IsNullOrWhiteSpace(runtimeDirectory)
            ? LinuxAtomicFileStore.GetUserRuntimeDirectory()
            : runtimeDirectory;
        Directory.CreateDirectory(dir);

        var lockPath = Path.Combine(dir, LinuxClientConstants.LockFileName);
        var socketPath = ResolveSafeSocketPath(dir);

        FileStream? lockStream = null;
        try
        {
            lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var pidBytes = Encoding.UTF8.GetBytes($"{Environment.ProcessId}\n");
            lockStream.SetLength(0);
            lockStream.Write(pidBytes, 0, pidBytes.Length);
            lockStream.Flush(flushToDisk: true);
        }
        catch (IOException)
        {
            lockStream?.Dispose();
            return new LinuxSingleInstanceGuard(null, isPrimary: false, socketPath);
        }

        var guard = new LinuxSingleInstanceGuard(lockStream, isPrimary: true, socketPath);
        guard.StartUnixSocketListener();
        return guard;
    }

    public bool TrySignalPrimary(int timeoutMs = 1500)
    {
        if (IsPrimary)
        {
            return true;
        }
        if (!File.Exists(_socketPath))
        {
            return false;
        }

        try
        {
            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            client.SendTimeout = timeoutMs;
            client.ReceiveTimeout = timeoutMs;
            client.Connect(new UnixDomainSocketEndPoint(_socketPath));
            var payload = Encoding.UTF8.GetBytes("ACTIVATE\n");
            client.Send(payload);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveSafeSocketPath(string runtimeDir)
    {
        var preferred = Path.Combine(runtimeDir, LinuxClientConstants.ActivationSocketName);
        if (Encoding.UTF8.GetByteCount(preferred) <= 98)
        {
            return preferred;
        }

        // POSIX sockaddr_un.sun_path 上限为 108 字节，过长目录自动回退至短哈希路径
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(runtimeDir))))[..12].ToLowerInvariant();
        return Path.Combine(Path.GetTempPath(), $"zswms-{hash}.sock");
    }

    private void StartUnixSocketListener()
    {
        try
        {
            if (File.Exists(_socketPath))
            {
                File.Delete(_socketPath);
            }
        }
        catch
        {
            // 忽略残留清理失败
        }

        var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(_socketPath));
        LinuxAtomicFileStore.RestrictFilePermissions(_socketPath);
        server.Listen(8);
        _listenerSocket = server;

        _listenerCts = new CancellationTokenSource();
        var ct = _listenerCts.Token;
        _listenerTask = Task.Run(async () =>
        {
            var buf = new byte[64];
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var conn = await server.AcceptAsync(ct).ConfigureAwait(false);
                    var read = await conn.ReceiveAsync(buf, SocketFlags.None, ct).ConfigureAwait(false);
                    if (read > 0)
                    {
                        var cmd = Encoding.UTF8.GetString(buf, 0, read).Trim();
                        if (string.Equals(cmd, "ACTIVATE", StringComparison.OrdinalIgnoreCase))
                        {
                            ActivateRequested?.Invoke();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(200, ct).ConfigureAwait(false);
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
        try { _listenerSocket?.Dispose(); } catch { }
        try { _listenerTask?.Wait(300); } catch { }
        _listenerCts?.Dispose();

        if (IsPrimary)
        {
            try
            {
                if (File.Exists(_socketPath))
                {
                    File.Delete(_socketPath);
                }
            }
            catch
            {
                // 忽略退出清理异常
            }
        }

        _lockStream?.Dispose();
    }
}
