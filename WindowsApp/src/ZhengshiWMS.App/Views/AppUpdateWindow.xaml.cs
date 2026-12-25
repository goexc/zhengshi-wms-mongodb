using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.App.Views;

public partial class AppUpdateWindow : FluentWindow
{
    private readonly IAppUpdateService _updateService;
    private readonly AppVersionCheckData _versionInfo;
    private readonly bool _isForce;
    private CancellationTokenSource? _downloadCts;
    private bool _downloading;
    private bool _isClosed;

    public AppUpdateWindow(IAppUpdateService updateService, AppVersionCheckData versionInfo)
    {
        InitializeComponent();
        _updateService = updateService;
        _versionInfo = versionInfo;
        _isForce = string.Equals(versionInfo.UpdateMode?.Trim(), "force", StringComparison.OrdinalIgnoreCase);

        HeadingText.Text = string.IsNullOrWhiteSpace(versionInfo.Title)
            ? $"发现新版本 v{versionInfo.LatestVersionName}"
            : versionInfo.Title;

        var sizeText = versionInfo.FileSize > 0
            ? $" · 安装包 {versionInfo.FileSize / (1024d * 1024d):0.0} MB"
            : string.Empty;
        VersionMetaText.Text = $"当前 v{ClientConstants.AppVersion}  →  最新 v{versionInfo.LatestVersionName}{sizeText}";
        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(versionInfo.ReleaseNotes)
            ? "包含稳定性优化与功能增强。"
            : versionInfo.ReleaseNotes;
        ForceNoticeBanner.Visibility = _isForce ? Visibility.Visible : Visibility.Collapsed;
        LaterBtn.Content = _isForce ? "暂不升级" : "稍后提醒";
        BrowserDownloadBtn.IsEnabled = !string.IsNullOrWhiteSpace(versionInfo.DownloadUrl);
        InstallBtn.IsEnabled = !string.IsNullOrWhiteSpace(versionInfo.DownloadUrl);
        StatusText.Text = string.IsNullOrWhiteSpace(versionInfo.Sha256)
            ? "当前发布记录未包含 SHA-256 校验值，请改用浏览器下载或联系管理员核对。"
            : $"SHA-256 校验：{versionInfo.Sha256[..Math.Min(16, versionInfo.Sha256.Length)]}…";

        Closed += (_, _) =>
        {
            _isClosed = true;
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = null;
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_downloading)
        {
            _downloadCts?.Cancel();
        }
        base.OnClosing(e);
    }

    private async void OnDownloadAndInstallClick(object sender, RoutedEventArgs e)
    {
        if (_downloading || _isClosed) return;
        _downloading = true;
        InstallBtn.IsEnabled = false;
        LaterBtn.IsEnabled = false;
        DownloadProgressBar.Visibility = Visibility.Visible;
        DownloadProgressBar.Value = 0;
        StatusText.Text = "正在下载新版安装包并校验完整性……";

        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;
        var progress = new Progress<double>(p =>
        {
            if (_isClosed) return;
            DownloadProgressBar.Value = Math.Round(p * 100, 1);
            StatusText.Text = $"正在下载安装包：{Math.Round(p * 100)}%";
        });

        try
        {
            var localInstaller = await _updateService.DownloadInstallerAsync(_versionInfo, progress, ct);
            if (_isClosed) return;
            StatusText.Text = "SHA-256 校验通过，正在启动安装程序……";
            _updateService.LaunchInstaller(localInstaller);
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (OperationCanceledException)
        {
            if (!_isClosed) StatusText.Text = "下载已取消。";
        }
        catch (Exception ex)
        {
            if (!_isClosed) StatusText.Text = $"更新失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            _downloading = false;
            if (!_isClosed)
            {
                InstallBtn.IsEnabled = !string.IsNullOrWhiteSpace(_versionInfo.DownloadUrl);
                LaterBtn.IsEnabled = true;
            }
        }
    }

    private void OnOpenBrowserClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _updateService.OpenDownloadUrlInBrowser(_versionInfo.DownloadUrl);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"无法打开浏览器下载：{ApiErrorFormatter.Format(ex)}";
        }
    }

    private void OnLaterClick(object sender, RoutedEventArgs e)
    {
        if (_downloading)
        {
            _downloadCts?.Cancel();
        }
        DialogWindowHelper.SafeClose(this, false);
    }
}
