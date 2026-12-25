using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Infrastructure.Files;

/// <summary>
/// Windows 客户端版本检测、SHA-256 完整性校验下载与安装包拉起服务。
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    private readonly IWmsApiClient _apiClient;
    private readonly string _updateDir;

    public AppUpdateService(IWmsApiClient apiClient, string? updateDirectory = null)
    {
        _apiClient = apiClient;
        _updateDir = string.IsNullOrWhiteSpace(updateDirectory)
            ? Path.Combine(Path.GetTempPath(), "ZhengshiWMS", "updates")
            : updateDirectory;
    }

    public Task<AppVersionCheckData> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        return _apiClient.CheckAppVersionAsync(
            ClientConstants.DeviceType,
            ClientConstants.VersionCode,
            ClientConstants.AppVersion,
            ClientConstants.AppId,
            ct);
    }

    private static readonly HashSet<string> AllowedInstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".zip"
    };

    public async Task<string> DownloadInstallerAsync(
        AppVersionCheckData versionInfo,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(versionInfo.DownloadUrl))
        {
            throw new InvalidOperationException("更新记录未提供有效下载地址");
        }

        var expectedHash = (versionInfo.Sha256 ?? string.Empty).Trim();
        if (!IsValidSha256Hex(expectedHash))
        {
            throw new InvalidOperationException("更新记录缺少有效的 SHA-256 校验值，出于安全策略已中止自动下载，请联系管理员核对发布记录。");
        }

        Directory.CreateDirectory(_updateDir);
        var fallbackName = string.IsNullOrWhiteSpace(versionInfo.LatestVersionName)
            ? "ZhengshiWMS-Setup.exe"
            : $"ZhengshiWMS-Setup-{versionInfo.LatestVersionName.Trim()}.exe";
        var urlFileName = ExtractSafeFileName(versionInfo.DownloadUrl, fallbackName);
        var destination = ResolveContainedPath(_updateDir, urlFileName);
        var tempPath = destination + $".{Guid.NewGuid():N}.downloading";

        try
        {
            await _apiClient.DownloadFileAsync(
                versionInfo.DownloadUrl,
                tempPath,
                maxBytes: 300L * 1024 * 1024,
                progress: progress,
                ct: ct).ConfigureAwait(false);

            var actualHash = await ComputeSha256Async(tempPath, ct).ConfigureAwait(false);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("安装包 SHA-256 校验不通过，已中止安装，请稍后重试或联系管理员。");
            }

            File.Move(tempPath, destination, overwrite: true);
            return destination;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public void LaunchInstaller(string installerPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath))
        {
            throw new FileNotFoundException("安装包文件不存在", installerPath);
        }

        var fullPath = Path.GetFullPath(installerPath);
        if (Uri.TryCreate(fullPath, UriKind.Absolute, out var fileUri) && fileUri.IsUnc)
        {
            throw new InvalidOperationException("出于安全策略，禁止直接运行网络共享路径安装包。");
        }
        var rootDir = Path.GetFullPath(_updateDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("安装包路径超出受信任更新目录范围，已拒绝启动。");
        }
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("安装包文件不存在", fullPath);
        }

        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        if (!AllowedInstallerExtensions.Contains(ext))
        {
            throw new InvalidOperationException($"不支持自动打开的安装包格式：{ext}");
        }

        System.Diagnostics.Process.Start(new ProcessStartInfo
        {
            FileName = fullPath,
            UseShellExecute = true
        });
    }

    public void OpenDownloadUrlInBrowser(string url)
    {
        var resolved = WmsHttpTransport.ResolveAssetUrl(_apiClient.BaseUrl, url);
        if (!Uri.TryCreate(resolved, UriKind.Absolute, out var uri) || !WmsHttpTransport.IsHttpOrHttps(uri))
        {
            throw new InvalidOperationException("下载地址协议不安全，已阻止打开。");
        }
        System.Diagnostics.Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool IsValidSha256Hex(string value)
    {
        if (value.Length != 64) return false;
        foreach (var ch in value)
        {
            var isHex = (ch is >= '0' and <= '9')
                        || (ch is >= 'a' and <= 'f')
                        || (ch is >= 'A' and <= 'F');
            if (!isHex) return false;
        }
        return true;
    }

    private static string ResolveContainedPath(string rootDir, string fileName)
    {
        var baseFull = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(baseFull, fileName));
        if (!candidate.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("安装包文件名不合法。");
        }
        return candidate;
    }

    private static string ExtractSafeFileName(string url, string fallback)
    {
        string? rawSegment = null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var abs))
        {
            rawSegment = Path.GetFileName(abs.LocalPath);
        }
        else
        {
            rawSegment = Path.GetFileName((url ?? string.Empty).Split('?', '#')[0].Replace('\\', '/'));
        }

        if (!string.IsNullOrWhiteSpace(rawSegment))
        {
            var sanitized = SanitizeFileName(rawSegment, allowEmptyFallback: true);
            var ext = Path.GetExtension(sanitized);
            if (!string.IsNullOrWhiteSpace(sanitized)
                && sanitized is not ("." or "..")
                && AllowedInstallerExtensions.Contains(ext))
            {
                return sanitized;
            }
        }

        var safeFallback = SanitizeFileName(fallback, allowEmptyFallback: false);
        if (!AllowedInstallerExtensions.Contains(Path.GetExtension(safeFallback)))
        {
            safeFallback += ".exe";
        }
        return safeFallback;
    }

    private static string SanitizeFileName(string name, bool allowEmptyFallback = false)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name
            .Where(ch => ch >= 0x20 && ch != 0x7F)
            .Select(ch => invalid.Contains(ch) ? '_' : ch)
            .ToArray())
            .Trim()
            .TrimEnd('.');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned is "." or "..")
        {
            return allowEmptyFallback ? string.Empty : "ZhengshiWMS-Setup.exe";
        }
        return cleaned;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignore cleanup errors
        }
    }
}
