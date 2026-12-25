using System.IO;

namespace ZhengshiWMS.Infrastructure.Storage;

public static class AtomicFileStore
{
    public const string BackupSuffix = ".bak";

    public static string GetUserConfigDirectory()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "ZhengshiWMS");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetLocalDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "ZhengshiWMS");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void WriteAtomicWithBackup(string filePath, byte[] data, Action<byte[]> validator)
    {
        validator(data);
        var dir = Path.GetDirectoryName(filePath) ?? throw new ArgumentException("无效文件路径", nameof(filePath));
        Directory.CreateDirectory(dir);

        var backupPath = filePath + BackupSuffix;
        if (File.Exists(filePath))
        {
            try
            {
                var existing = File.ReadAllBytes(filePath);
                validator(existing);
                WriteTempAndMove(backupPath, existing);
            }
            catch
            {
                // 如果原主文件本身损坏，不覆盖现有有效备份
            }
        }

        WriteTempAndMove(filePath, data);
    }

    public static byte[]? ReadWithBackup(string filePath, Action<byte[]> validator)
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
                WriteTempAndMove(filePath, backup);
            }
            catch
            {
                // 尽力修复主文件即可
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
        Exception? firstError = null;
        foreach (var candidate in new[] { filePath, filePath + BackupSuffix })
        {
            try
            {
                if (File.Exists(candidate))
                {
                    File.Delete(candidate);
                }
            }
            catch (Exception ex)
            {
                firstError ??= ex;
            }
        }
        if (firstError is not null)
        {
            throw firstError;
        }
    }

    private static void WriteTempAndMove(string targetPath, byte[] data)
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
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
