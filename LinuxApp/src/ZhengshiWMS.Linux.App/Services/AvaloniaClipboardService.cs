using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Linux.App.Services;

public sealed class AvaloniaClipboardService : IClipboardService
{
    private readonly Func<Window?> _ownerProvider;

    public AvaloniaClipboardService(Func<Window?> ownerProvider)
    {
        _ownerProvider = ownerProvider;
    }

    public void SetText(string text)
    {
        var value = text ?? string.Empty;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var clipboard = _ownerProvider()?.Clipboard;
                if (clipboard is not null)
                {
                    await clipboard.SetTextAsync(value);
                }
            }
            catch
            {
                // 剪贴板访问失败忽略
            }
        });
    }
}
