using ZhengshiWMS.Linux.Infrastructure.Configuration;

namespace ZhengshiWMS.Linux.Infrastructure.Storage;

/// <summary>
/// 遵循 Freedesktop XDG 规范的原子文件存储（先备份有效 .bak → 写随机 .tmp + Flush(true) → 覆盖，读损坏自动从 .bak 恢复，敏感文件自动设置 0600 权限）。
/// </summary>
public static class LinuxAtomicFileStore
{
    public const string BackupSuffix = ".bak";

    public static string GetUserConfigDirectory()
    {
        var baseDir = GetXdgDir("XDG_CONFIG_HOME", Environment.SpecialFolder.ApplicationData, ".config");
        return EnsureDirectory(Path.Combine(baseDir, LinuxClientConstants.AppDirectoryName), restrictMode: false);
    }

    public static string GetUserDataDirectory()
    {
        var baseDir = GetXdgDir("XDG_DATA_HOME", Environment.SpecialFolder.LocalApplicationData, Path.Combine(".local", "share"));
        return EnsureDirectory(Path.Combine(baseDir, LinuxClientConstants.AppDirectoryName), restrictMode: true);
    }

    public static string GetUserStateDirectory()
    {
        var baseDir = GetXdgDir("XDG_STATE_HOME", Environment.SpecialFolder.LocalApplicationData, Path.Combine(".local", "state"));
        return EnsureDirectory(Path.Combine(baseDir, LinuxClientConstants.AppDirectoryName), restrictMode: false);
    }

    public static string GetUserCacheDirectory()
    {
        var baseDir = GetXdgDir("XDG_CACHE_HOME", Environment.SpecialFolder.LocalApplicationData, ".cache");
        return EnsureDirectory(Path.Combine(baseDir, LinuxClientConstants.AppDirectoryName), restrictMode: false);
    }

    public static string GetUserRuntimeDirectory()
    {
        var xdgRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(xdgRuntime) && Directory.Exists(xdgRuntime))
        {
            return EnsureDirectory(Path.Combine(xdgRuntime, "zhengshi-wms"), restrictMode: true);
        }

        var userTag = SanitizeSegment(Environment.UserName);
        var fallback = Path.Combine(Path.GetTempPath(), $"zhengshi-wms-{userTag}");
        return EnsureDirectory(fallback, restrictMode: true);
    }

    public static void WriteAtomicWithBackup(
        string filePath,
        byte[] data,
        Action<byte[]> validator,
        bool restrictPermissions = false)
    {
        validator(data);
        var dir = Path.GetDirectoryName(filePath) ?? throw new ArgumentException("无效文件路径", nameof(filePath));
        EnsureDirectory(dir, restrictPermissions);

        var backupPath = filePath + BackupSuffix;
        if (File.Exists(filePath))
        {
            try
            {
                var existing = File.ReadAllBytes(filePath);
                validator(existing);
                WriteTempAndMove(backupPath, existing, restrictPermissions);
            }
            catch
            {
                // 如果原主文件损坏，保留现有有效备份不覆盖
            }
        }

        WriteTempAndMove(filePath, data, restrictPermissions);
    }

    public static byte[]? ReadWithBackup(string filePath, Action<byte[]> validator, bool restrictPermissions = false)
    {
        var primaryExists = File.Exists(filePath);
        if (primaryExists)
        {
            try
            {
                var primary = File.ReadAllBytes(filePath);
                validator(primary);
                return primary;
            }
            catch
            {
                // 回退至备份
            }
        }

        var backupPath = filePath + BackupSuffix;
        if (File.Exists(backupPath))
        {
            var backup = File.ReadAllBytes(backupPath);
            validator(backup);
            try
            {
                WriteTempAndMove(filePath, backup, restrictPermissions);
            }
            catch
            {
                // 尽力自愈主文件
            }
            return backup;
        }

        if (primaryExists)
        {
            throw new InvalidDataException($"文件与备份均已损坏：{Path.GetFileName(filePath)}");
        }

        return null;
    }

    public static void DeleteWithBackup(string filePath)
    {
        TryDelete(filePath);
        TryDelete(filePath + BackupSuffix);
    }

    public static void RestrictFilePermissions(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // 非 POSIX 文件系统或只读挂载忽略
        }
    }

    private static string GetXdgDir(string envVar, Environment.SpecialFolder fallbackSpecialFolder, string unixRelative)
    {
        var envVal = Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(envVal))
        {
            return envVal.Trim();
        }

        if (!OperatingSystem.IsWindows())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                return Path.Combine(home, unixRelative);
            }
        }

        var special = Environment.GetFolderPath(fallbackSpecialFolder);
        return string.IsNullOrWhiteSpace(special) ? Path.GetTempPath() : special;
    }

    private static string EnsureDirectory(string dir, bool restrictMode)
    {
        Directory.CreateDirectory(dir);
        if (restrictMode && !OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch
            {
                // 忽略不支持 chmod 的文件系统
            }
        }
        return dir;
    }

    private static void WriteTempAndMove(string targetPath, byte[] data, bool restrictPermissions)
    {
        var dir = Path.GetDirectoryName(targetPath)!;
        var tempPath = Path.Combine(dir, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(flushToDisk: true);
            }

            if (restrictPermissions)
            {
                RestrictFilePermissions(tempPath);
            }

            File.Move(tempPath, targetPath, overwrite: true);
            if (restrictPermissions)
            {
                RestrictFilePermissions(targetPath);
            }
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 忽略删除残留
        }
    }

    private static string SanitizeSegment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "user";
        var chars = raw.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return chars.Length == 0 ? "user" : new string(chars);
    }
}
