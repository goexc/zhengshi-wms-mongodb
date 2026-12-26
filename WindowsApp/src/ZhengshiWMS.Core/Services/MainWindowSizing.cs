using ZhengshiWMS.Core.Configuration;

namespace ZhengshiWMS.Core.Services;

public readonly record struct ScreenRect(double Left, double Top, double Width, double Height);

public readonly record struct ResolvedWindowBounds(
    double MinWidth,
    double MinHeight,
    double Width,
    double Height,
    double Left,
    double Top,
    bool Maximized);

/// <summary>
/// 主窗口尺寸策略：保证一体化纸单（8/9 列明细表）、4 列筛选表单与侧边栏同屏不变形、不换行，
/// 同时对小分辨率/高 DPI 缩放屏幕自动贴合工作区避免裁切或遮挡任务栏。
/// </summary>
public static class MainWindowSizing
{
    public const double DefaultStartupWidth = 1480d;
    public const double DefaultStartupHeight = 920d;
    public const double DefaultMinWidth = 1280d;
    public const double DefaultMinHeight = 760d;
    public const double AbsoluteFloorWidth = 960d;
    public const double AbsoluteFloorHeight = 600d;

    public static ResolvedWindowBounds ResolveInitialBounds(
        WindowLayoutConfig? savedLayout,
        ScreenRect workArea,
        ScreenRect virtualScreen)
    {
        var safeWorkW = workArea.Width > 0 ? workArea.Width : DefaultStartupWidth;
        var safeWorkH = workArea.Height > 0 ? workArea.Height : DefaultStartupHeight;
        var safeVirtW = virtualScreen.Width > 0 ? virtualScreen.Width : safeWorkW;
        var safeVirtH = virtualScreen.Height > 0 ? virtualScreen.Height : safeWorkH;

        // 小屏/高缩放时自动收缩最小尺寸上限，防止窗口超出工作区或遮挡任务栏
        var minW = Math.Min(DefaultMinWidth, Math.Max(AbsoluteFloorWidth, Math.Floor(safeWorkW)));
        var minH = Math.Min(DefaultMinHeight, Math.Max(AbsoluteFloorHeight, Math.Floor(safeWorkH)));
        if (safeWorkW < minW) minW = Math.Floor(safeWorkW);
        if (safeWorkH < minH) minH = Math.Floor(safeWorkH);

        // 默认启动尺寸：1480×920，若工作区更小则贴合工作区并居中
        var defaultW = Math.Clamp(DefaultStartupWidth, minW, Math.Max(minW, Math.Floor(safeWorkW)));
        var defaultH = Math.Clamp(DefaultStartupHeight, minH, Math.Max(minH, Math.Floor(safeWorkH)));
        var defaultLeft = workArea.Left + Math.Max(0d, Math.Floor((safeWorkW - defaultW) / 2d));
        var defaultTop = workArea.Top + Math.Max(0d, Math.Floor((safeWorkH - defaultH) / 2d));

        if (savedLayout is null || !savedLayout.BoundsSet)
        {
            return new ResolvedWindowBounds(minW, minH, defaultW, defaultH, defaultLeft, defaultTop, Maximized: false);
        }

        // 旧配置保存的还原尺寸若低于新的最小防变形尺寸，自动升级为默认舒适尺寸（仍保留最大化偏好）
        if (savedLayout.Width < minW || savedLayout.Height < minH)
        {
            return new ResolvedWindowBounds(minW, minH, defaultW, defaultH, defaultLeft, defaultTop, savedLayout.Maximized);
        }

        var restoredW = Math.Clamp(savedLayout.Width, minW, Math.Max(minW, safeVirtW));
        var restoredH = Math.Clamp(savedLayout.Height, minH, Math.Max(minH, safeVirtH));
        var maxLeft = Math.Max(virtualScreen.Left, virtualScreen.Left + safeVirtW - restoredW);
        var maxTop = Math.Max(virtualScreen.Top, virtualScreen.Top + safeVirtH - restoredH);
        var restoredLeft = Math.Clamp(savedLayout.Left, virtualScreen.Left, maxLeft);
        var restoredTop = Math.Clamp(savedLayout.Top, virtualScreen.Top, maxTop);

        return new ResolvedWindowBounds(minW, minH, restoredW, restoredH, restoredLeft, restoredTop, savedLayout.Maximized);
    }
}
