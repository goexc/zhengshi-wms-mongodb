using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Infrastructure.Files;

/// <summary>
/// 多格式附件（图片 / PDF / OFD / Word / Excel）本地缓存、另存与系统默认程序打开服务。
/// 退出登录或关闭程序时统一清理临时预览目录。
/// </summary>
public sealed class AttachmentFileService : IAttachmentFileService
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"
    };

    private static readonly HashSet<string> SafeShellOpenExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp",
        ".pdf", ".ofd", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt"
    };

    private readonly IMediaApiClient _mediaClient;
    private readonly string _previewDir;

    public AttachmentFileService(IMediaApiClient mediaClient, string? previewDirectory = null)
    {
        _mediaClient = mediaClient;
        _previewDir = string.IsNullOrWhiteSpace(previewDirectory)
            ? Path.Combine(Path.GetTempPath(), "ZhengshiWMS", "preview")
            : previewDirectory;
    }

    public bool IsImageReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return false;
        var fileName = ResolveFileName(reference);
        return ImageExtensions.Contains(Path.GetExtension(fileName));
    }

    public string ResolveFileName(string reference)
    {
        var trimmed = (reference ?? string.Empty).Trim();
        var withoutQuery = trimmed.Split('?', '#')[0].Replace('\\', '/');
        var candidate = Path.GetFileName(withoutQuery);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "attachment.bin";
        }
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(candidate.Length);
        foreach (var ch in candidate)
        {
            if (ch < 0x20 || ch == 0x7F) continue;
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }
        var safe = sb.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(safe) || safe is "." or "..")
        {
            return "attachment.bin";
        }
        if (safe.Length > 100)
        {
            var ext = Path.GetExtension(safe);
            var stem = Path.GetFileNameWithoutExtension(safe);
            var keep = Math.Max(1, 100 - ext.Length);
            safe = stem[..Math.Min(stem.Length, keep)] + ext;
        }
        return safe;
    }

    public async Task<string> DownloadToPreviewCacheAsync(
        string reference,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(_previewDir);
        var hashPrefix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reference.Trim())))[..12].ToLowerInvariant();
        var fileName = ResolveFileName(reference);
        var localPath = Path.Combine(_previewDir, $"{hashPrefix}_{fileName}");

        if (File.Exists(localPath) && new FileInfo(localPath).Length > 0)
        {
            progress?.Report(1d);
            return localPath;
        }

        var bytes = await _mediaClient.DownloadAttachmentAsync(reference, progress, ct).ConfigureAwait(false);
        var tempPath = $"{localPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
            File.Move(tempPath, localPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
        return localPath;
    }

    public async Task SaveAsAsync(
        string reference,
        string destinationFilePath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var bytes = await _mediaClient.DownloadAttachmentAsync(reference, progress, ct).ConfigureAwait(false);
        var dir = Path.GetDirectoryName(destinationFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        await File.WriteAllBytesAsync(destinationFilePath, bytes, ct).ConfigureAwait(false);
    }

    public void OpenWithDefaultApp(string localFilePath)
    {
        if (string.IsNullOrWhiteSpace(localFilePath))
        {
            throw new FileNotFoundException("本地预览附件不存在", localFilePath);
        }
        var fullPath = Path.GetFullPath(localFilePath);
        if (Uri.TryCreate(fullPath, UriKind.Absolute, out var uri) && uri.IsUnc)
        {
            throw new InvalidOperationException("出于安全策略，禁止直接打开网络共享路径附件。");
        }
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("本地预览附件不存在", fullPath);
        }
        var ext = Path.GetExtension(fullPath);
        if (!SafeShellOpenExtensions.Contains(ext))
        {
            throw new InvalidOperationException($"出于安全策略，不支持直接启动该类型附件（{ext}），请改用另存为。");
        }

        System.Diagnostics.Process.Start(new ProcessStartInfo
        {
            FileName = fullPath,
            UseShellExecute = true
        });
    }

    public void CleanupPreviewCache()
    {
        try
        {
            if (Directory.Exists(_previewDir))
            {
                Directory.Delete(_previewDir, recursive: true);
            }
        }
        catch
        {
            // ignore locked preview files on exit
        }
    }
}
