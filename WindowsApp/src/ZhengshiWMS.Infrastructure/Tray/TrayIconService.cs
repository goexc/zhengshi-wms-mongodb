using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ZhengshiWMS.Infrastructure.Tray;

public sealed record TrayMenuState(
    bool IsLoggedIn,
    string UserDisplayName,
    string EnvironmentLabel,
    bool CanDispatch,
    bool CanFastReceipt);

public interface ITrayIconService : IDisposable
{
    event Action? OpenWindowRequested;
    event Action? OpenFastDispatchRequested;
    event Action? OpenFastReceiptRequested;
    event Action? LogoutRequested;
    event Action? ExitApplicationRequested;

    void Initialize(string? iconFilePath = null);
    void UpdateState(TrayMenuState state);
    void ShowMinimizedNoticeOnce();
}

/// <summary>
/// Windows 任务栏系统托盘常驻服务（基于原生 Shell_NotifyIcon / NotifyIcon）：
/// - 左键单击或双击均立即唤醒主窗口（面向中老年用户，消除单/双击困惑）
/// - 右键提供简洁大白话菜单（打开 / 极速开单 / 极速签收 / 退出登录 / 彻底退出程序）
/// - 首次最小化到托盘弹一次温和气泡提示，退出时彻底释放防止幽灵图标
/// </summary>
public sealed class TrayIconService : ITrayIconService
{
    private const int MaxTooltipLength = 63;

    private NotifyIcon? _notifyIcon;
    private ContextMenuStrip? _menu;
    private ToolStripMenuItem? _openItem;
    private ToolStripSeparator? _actionsSep;
    private ToolStripMenuItem? _dispatchItem;
    private ToolStripMenuItem? _fastReceiptItem;
    private ToolStripSeparator? _sessionSep;
    private ToolStripMenuItem? _logoutItem;
    private ToolStripMenuItem? _exitItem;
    private Icon? _ownedIcon;
    private bool _minimizedNoticeShown;
    private bool _disposed;

    public event Action? OpenWindowRequested;
    public event Action? OpenFastDispatchRequested;
    public event Action? OpenFastReceiptRequested;
    public event Action? LogoutRequested;
    public event Action? ExitApplicationRequested;

    public void Initialize(string? iconFilePath = null)
    {
        if (_disposed || _notifyIcon is not null)
        {
            return;
        }

        _menu = new ContextMenuStrip
        {
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Regular)
        };

        _openItem = new ToolStripMenuItem("打开正时 WMS")
        {
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold)
        };
        _openItem.Click += (_, _) => OpenWindowRequested?.Invoke();

        _actionsSep = new ToolStripSeparator();

        _dispatchItem = new ToolStripMenuItem("极速开单（无价送货单）");
        _dispatchItem.Click += (_, _) => OpenFastDispatchRequested?.Invoke();

        _fastReceiptItem = new ToolStripMenuItem("极速签收（手写补录）");
        _fastReceiptItem.Click += (_, _) => OpenFastReceiptRequested?.Invoke();

        _sessionSep = new ToolStripSeparator();

        _logoutItem = new ToolStripMenuItem("退出登录（切换账号）");
        _logoutItem.Click += (_, _) => LogoutRequested?.Invoke();

        _exitItem = new ToolStripMenuItem("彻底退出程序");
        _exitItem.Click += (_, _) => ExitApplicationRequested?.Invoke();

        _menu.Items.AddRange(
        [
            _openItem,
            _actionsSep,
            _dispatchItem,
            _fastReceiptItem,
            _sessionSep,
            _logoutItem,
            _exitItem
        ]);

        _ownedIcon = LoadTrayIcon(iconFilePath);

        _notifyIcon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = FormatTooltip("正时 WMS"),
            ContextMenuStrip = _menu,
            Visible = true
        };

        // 单击、双击左键或点击气泡提示均立即唤醒窗口，避免中老年用户分不清操作方式
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenWindowRequested?.Invoke();
            }
        };
        _notifyIcon.DoubleClick += (_, _) => OpenWindowRequested?.Invoke();
        _notifyIcon.BalloonTipClicked += (_, _) => OpenWindowRequested?.Invoke();

        UpdateState(new TrayMenuState(false, string.Empty, string.Empty, false, false));
    }

    public void UpdateState(TrayMenuState state)
    {
        if (_disposed || _notifyIcon is null || _menu is null)
        {
            return;
        }

        var tooltip = BuildTooltipText(state);
        _notifyIcon.Text = FormatTooltip(tooltip);

        if (_openItem is not null)
        {
            _openItem.Text = state.IsLoggedIn ? "打开正时 WMS 主界面" : "打开正时 WMS 登录窗口";
        }
        if (_dispatchItem is not null)
        {
            _dispatchItem.Visible = state.IsLoggedIn && state.CanDispatch;
        }
        if (_fastReceiptItem is not null)
        {
            _fastReceiptItem.Visible = state.IsLoggedIn && state.CanFastReceipt;
        }
        if (_actionsSep is not null)
        {
            _actionsSep.Visible = state.IsLoggedIn && (state.CanDispatch || state.CanFastReceipt);
        }
        if (_logoutItem is not null)
        {
            _logoutItem.Visible = state.IsLoggedIn;
        }
        if (_sessionSep is not null)
        {
            _sessionSep.Visible = true;
        }
    }

    public void ShowMinimizedNoticeOnce()
    {
        if (_disposed || _notifyIcon is null || _minimizedNoticeShown)
        {
            return;
        }
        _minimizedNoticeShown = true;
        try
        {
            _notifyIcon.ShowBalloonTip(
                timeout: 3500,
                tipTitle: "正时 WMS 已收起到右下角托盘",
                tipText: "程序仍在后台运行。点击右下角图标可随时打开，右键图标可彻底退出。",
                tipIcon: ToolTipIcon.Info);
        }
        catch
        {
            // 部分精简系统禁用气泡通知时忽略异常
        }
    }

    public static string BuildTooltipText(TrayMenuState state)
    {
        if (!state.IsLoggedIn)
        {
            return "正时 WMS（未登录）";
        }
        var name = string.IsNullOrWhiteSpace(state.UserDisplayName) ? "已登录" : state.UserDisplayName.Trim();
        var env = string.IsNullOrWhiteSpace(state.EnvironmentLabel) ? string.Empty : $" · {state.EnvironmentLabel.Trim()}";
        return $"正时 WMS - {name}{env}";
    }

    public static string FormatTooltip(string text)
    {
        var clean = (text ?? string.Empty).Trim();
        if (clean.Length <= MaxTooltipLength)
        {
            return clean;
        }
        return clean[..(MaxTooltipLength - 1)] + "…";
    }

    private static Icon? LoadTrayIcon(string? explicitPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            {
                return new Icon(explicitPath);
            }
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                return Icon.ExtractAssociatedIcon(exePath);
            }
        }
        catch
        {
            // 回退至系统默认图标
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_notifyIcon is not null)
        {
            try { _notifyIcon.Visible = false; } catch { }
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _menu?.Dispose();
        _menu = null;
        _ownedIcon?.Dispose();
        _ownedIcon = null;
    }
}
