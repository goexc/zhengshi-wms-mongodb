using System.IO;
using System.Text;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Infrastructure.Storage;

namespace ZhengshiWMS.Infrastructure.Diagnostics;

/// <summary>
/// 本地脱敏滚动日志（单文件上限 5 MB，保留 3 份轮转），严禁写入密码、Token 或敏感业务响应体。
/// </summary>
public sealed class RedactedFileLogger : IRedactedLogger
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int MaxArchives = 3;

    private readonly object _lock = new();
    public string LogFilePath { get; }

    public RedactedFileLogger(string? logFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(logFilePath))
        {
            LogFilePath = logFilePath;
        }
        else
        {
            var dir = Path.Combine(AtomicFileStore.GetLocalDataDirectory(), "logs");
            Directory.CreateDirectory(dir);
            LogFilePath = Path.Combine(dir, "windowsapp.log");
        }
    }

    public void Info(string message) => WriteLine("INFO", message);
    public void Warn(string message) => WriteLine("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        if (exception is null)
        {
            WriteLine("ERROR", message);
            return;
        }
        WriteLine("ERROR", $"{message} | type={exception.GetType().FullName}");
    }

    public void RecordRequest(string requestId, string method, string path, int? httpStatus, int? businessCode, long durationMs, string outcome)
    {
        WriteLine("HTTP",
            $"request_id={requestId} method={method} path={path} http={httpStatus?.ToString() ?? "-"} code={businessCode?.ToString() ?? "-"} duration_ms={durationMs} outcome={outcome}");
    }

    public string RecordIncident(string source, Exception exception)
    {
        var incidentId = $"INC-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var sb = new StringBuilder();
        sb.Append($"incident={incidentId} source={source} type={exception.GetType().FullName}");
        if (!string.IsNullOrWhiteSpace(exception.StackTrace))
        {
            sb.AppendLine();
            sb.Append(exception.StackTrace);
        }
        WriteLine("FATAL", sb.ToString());
        return incidentId;
    }

    private void WriteLine(string level, string text)
    {
        lock (_lock)
        {
            try
            {
                var dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                RotateIfNeeded();
                var sanitized = string.Equals(level, "FATAL", StringComparison.Ordinal)
                    ? text
                    : (text ?? string.Empty).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] {sanitized}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // 日志写入失败不应中断业务主流程
            }
        }
    }

    private void RotateIfNeeded()
    {
        var info = new FileInfo(LogFilePath);
        if (!info.Exists || info.Length < MaxFileBytes)
        {
            return;
        }
        for (var i = MaxArchives; i >= 1; i--)
        {
            var src = i == 1 ? LogFilePath : $"{LogFilePath}.{i - 1}";
            var dst = $"{LogFilePath}.{i}";
            if (File.Exists(src))
            {
                File.Move(src, dst, overwrite: true);
            }
        }
    }
}
