using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AppVersionQrWindow : FluentWindow
{
    private readonly AppVersionItem _version;
    private readonly string _downloadUrl;
    private readonly IClipboardService? _clipboard;
    private readonly byte[] _qrPng;

    public AppVersionQrWindow(AppVersionItem version, string resolvedDownloadUrl, IClipboardService? clipboard = null)
    {
        InitializeComponent();
        _version = version;
        _downloadUrl = resolvedDownloadUrl;
        _clipboard = clipboard;

        Title = $"Android 扫码下载 · v{version.VersionName}";
        WindowTitleBar.Title = Title;
        VersionHeaderText.Text = $"{version.Title}（v{version.VersionName} / code {version.VersionCode}）";
        MetaText.Text = $"文件：{version.OriginalFileName} ｜ 大小：{AclDomainHelper.FormatFileSize(version.FileSize)}";
        UrlText.Text = resolvedDownloadUrl;
        ShaText.Text = string.IsNullOrWhiteSpace(version.Sha256) ? string.Empty : $"SHA-256：{version.Sha256}";

        _qrPng = QrCodeHelper.EncodeOrderQrPng(resolvedDownloadUrl, pixelsPerModule: 10);
        QrImage.Source = QrCodeHelper.DecodeBitmapSource(_qrPng);
    }

    private void OnCopyUrlClick(object sender, RoutedEventArgs e)
        => CopyTextWithFeedback(_downloadUrl, "已复制安装包下载链接到剪贴板。");

    private void OnCopyShaClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_version.Sha256)) return;
        CopyTextWithFeedback(_version.Sha256, "已复制 SHA-256 校验哈希到剪贴板。");
    }

    private void CopyTextWithFeedback(string text, string successMessage)
    {
        try
        {
            if (_clipboard is not null)
            {
                _clipboard.SetText(text);
            }
            else
            {
                Clipboard.SetDataObject(text, true);
            }
            System.Windows.MessageBox.Show(this, successMessage, "复制成功", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"复制失败（剪贴板可能被其他程序占用）：{ex.Message}", "复制失败", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    private void OnSavePngClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "保存下载二维码 PNG",
            FileName = $"ShuangxiWMS-v{_version.VersionName}-{_version.VersionCode}-qrcode.png",
            Filter = "PNG 图片 (*.png)|*.png"
        };
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            try
            {
                File.WriteAllBytes(dlg.FileName, _qrPng);
                System.Windows.MessageBox.Show(this, $"二维码已保存至：\r\n{dlg.FileName}", "保存成功", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, $"保存二维码文件失败：{ex.Message}", "保存失败", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
    }

    private void OnOpenBrowserClick(object sender, RoutedEventArgs e)
    {
        if (!DialogWindowHelper.IsSafeHttpUrl(_downloadUrl, out var uri))
        {
            System.Windows.MessageBox.Show(this, "下载链接协议不安全，已阻止打开。", "无法打开", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri!.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "打开失败", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
