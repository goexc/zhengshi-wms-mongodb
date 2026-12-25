using System.Runtime.InteropServices;
using System.Threading;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Infrastructure.Desktop;

public sealed class WpfClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        var value = text ?? string.Empty;
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => SetTextWithRetry(value));
            return;
        }
        SetTextWithRetry(value);
    }

    private static void SetTextWithRetry(string value)
    {
        // Windows 剪贴板可能被远程桌面/输入法/截屏工具短暂占用抛出 CLIPBRD_E_CANT_OPEN (0x800401D0)
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetDataObject(value, true);
                return;
            }
            catch (COMException) when (attempt < 4)
            {
                Thread.Sleep(25);
            }
        }
    }
}
