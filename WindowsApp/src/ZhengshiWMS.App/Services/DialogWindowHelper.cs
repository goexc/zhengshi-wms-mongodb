using System.Windows;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Services;

/// <summary>
/// 模态窗安全关闭与外部链接协议校验工具，防止窗口提前关闭或异步回调竞态抛出 InvalidOperationException。
/// </summary>
public static class DialogWindowHelper
{
    public static void SafeClose(Window window, bool? dialogResult = null)
    {
        if (window is null) return;
        if (!window.IsLoaded && !window.IsVisible)
        {
            return;
        }

        if (dialogResult.HasValue)
        {
            try
            {
                window.DialogResult = dialogResult;
            }
            catch (InvalidOperationException)
            {
                // 非模态展示或窗口已进入关闭流程时忽略 DialogResult 设置
            }
        }

        try
        {
            window.Close();
        }
        catch (InvalidOperationException)
        {
            // 窗口正在关闭或已关闭
        }
    }

    public static bool IsSafeHttpUrl(string? url, out Uri? uri)
    {
        uri = null;
        var trimmed = (url ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)) return false;
        if (!WmsHttpTransport.IsHttpOrHttps(parsed)) return false;
        uri = parsed;
        return true;
    }
}
