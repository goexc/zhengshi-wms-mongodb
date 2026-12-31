using System.Text;
using System.Text.RegularExpressions;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.Infrastructure.Configuration;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Infrastructure.Diagnostics;

/// <summary>
/// 本地滚动脱敏日志（$XDG_STATE_HOME/ZhengshiWMS/logs/linuxapp.log，5 MB × 3 轮转），严禁打印密码与 Token。
/// </summary>
public sealed partial class LinuxRedactedLogger : IRedactedLogger
{
    private const long MaxFileSizeBytes = 5 * 1024 * 1024;
    private const int MaxArchives = 3;

    private readonly object _sync = new();

    public string LogFilePath { get; }

    public LinuxRedactedLogger(string? logFilePath = null)
    {
        LogFilePath = string.IsNullOrWhiteSpace(logFilePath)
            ? Path.Combine(LinuxAtomicFileStore.GetUserStateDirectory(), "logs", LinuxClientConstants.LogFileName)
            : logFilePath;
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var body = exception is null
            ? message
            : $"{message} | {exception.GetType().Name}: {exception.Message}";
        Write("ERROR", body);
    }

    public void RecordRequest(
        string requestId,
        string method,
        string path,
        int? httpStatus,
        int? businessCode,
        long durationMs,
        string outcome)
    {
        var statusStr = httpStatus?.ToString() ?? "-";
        var codeStr = businessCode?.ToString() ?? "-";
        Write("HTTP", $"req={requestId} {method} {path} http={statusStr} code={codeStr} ms={durationMs} outcome={outcome}");
    }

    public string RecordIncident(string source, Exception exception)
    {
        var incidentId = $"LX-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..24];
        Write("FATAL", $"incident={incidentId} source={source} type={exception.GetType().FullName} msg={exception.Message}");
        return incidentId;
    }

    public static string Redact(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        var text = JwtRegex().Replace(raw, "[REDACTED_JWT]");
        text = SensitiveFieldRegex().Replace(text, "$1[REDACTED]");
        return text;
    }

    private void Write(string level, string message)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] {Redact(message)}{Environment.NewLine}";
        lock (_sync)
        {
            try
            {
                var dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                RotateIfNeeded();
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
                LinuxAtomicFileStore.RestrictFilePermissions(LogFilePath);
            }
            catch
            {
                // 日志写入失败不应中断业务
            }
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(LogFilePath)) return;
        var info = new FileInfo(LogFilePath);
        if (info.Length < MaxFileSizeBytes) return;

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

    [GeneratedRegex(@"(?i)((?:password|passwd|token|authorization|secret|cookie)\s*[:=]\s*)[^\s,;""']+", RegexOptions.Compiled)]
    private static partial Regex SensitiveFieldRegex();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();
}
