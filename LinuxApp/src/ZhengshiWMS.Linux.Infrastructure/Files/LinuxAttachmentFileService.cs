using System.Diagnostics;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Infrastructure.Files;

/// <summary>
/// Linux 附件下载缓存与系统默认程序打开（xdg-open，带安全后缀白名单与退出自动清理）。
/// </summary>
public sealed class LinuxAttachmentFileService : IAttachmentFileService
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"
    };

    private static readonly HashSet<string> SafeOpenExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp",
        ".pdf", ".ofd", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt"
    };

    private readonly IWmsApiClient _apiClient;
    private readonly string _previewCacheDir;

    public LinuxAttachmentFileService(IWmsApiClient apiClient, string? previewCacheDir = null)
    {
        _apiClient = apiClient;
        _previewCacheDir = string.IsNullOrWhiteSpace(previewCacheDir)
            ? Path.Combine(LinuxAtomicFileStore.GetUserCacheDirectory(), "preview-cache")
            : previewCacheDir;
    }

    public bool IsImageReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return false;
        var ext = Path.GetExtension(ResolveFileName(reference));
        return !string.IsNullOrEmpty(ext) && ImageExtensions.Contains(ext);
    }

    public string ResolveFileName(string reference)
    {
        var raw = (reference ?? string.Empty).Trim();
        var q = raw.IndexOfAny(['?', '#']);
        if (q >= 0) raw = raw[..q];
        var name = Path.GetFileName(raw);
        return string.IsNullOrWhiteSpace(name) ? "attachment.bin" : name;
    }

    public async Task<string> DownloadToPreviewCacheAsync(string reference, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_previewCacheDir);
        var fileName = ResolveFileName(reference);
        var target = Path.Combine(_previewCacheDir, $"{Guid.NewGuid():N}_{fileName}");
        var bytes = await _apiClient.DownloadAttachmentAsync(reference, progress, ct).ConfigureAwait(false);
        await File.WriteAllBytesAsync(target, bytes, ct).ConfigureAwait(false);
        return target;
    }

    public async Task SaveAsAsync(string reference, string destinationFilePath, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(destinationFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var bytes = await _apiClient.DownloadAttachmentAsync(reference, progress, ct).ConfigureAwait(false);
        await File.WriteAllBytesAsync(destinationFilePath, bytes, ct).ConfigureAwait(false);
    }

    public void OpenWithDefaultApp(string localFilePath)
    {
        if (string.IsNullOrWhiteSpace(localFilePath) || !File.Exists(localFilePath))
        {
            throw new FileNotFoundException("待打开的本地文件不存在", localFilePath);
        }

        var ext = Path.GetExtension(localFilePath);
        if (string.IsNullOrEmpty(ext) || !SafeOpenExtensions.Contains(ext))
        {
            throw new InvalidOperationException($"出于安全策略，禁止直接打开后缀为「{ext}」的文件。");
        }

        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo { FileName = localFilePath, UseShellExecute = true }
            : new ProcessStartInfo { FileName = "xdg-open", ArgumentList = { localFilePath }, UseShellExecute = false };

        System.Diagnostics.Process.Start(psi);
    }

    public void CleanupPreviewCache()
    {
        try
        {
            if (Directory.Exists(_previewCacheDir))
            {
                Directory.Delete(_previewCacheDir, recursive: true);
            }
        }
        catch
        {
            // 退出清理忽略异常
        }
    }
}
