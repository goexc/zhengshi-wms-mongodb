using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private readonly SessionManager _sessionManager;
    private bool _allowClose;
    private bool _initialized;

    public event Action? HiddenToTray;

    public MainWindow(MainViewModel vm, SessionManager sessionManager)
    {
        InitializeComponent();
        _vm = vm;
        _sessionManager = sessionManager;
        DataContext = _vm;

        RestoreWindowBounds();
        Loaded += async (_, _) =>
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"主工作台初始化失败：{ex.Message}",
                    "初始化异常",
                    System.Windows.MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        };
        Closing += OnMainWindowClosing;
    }

    public void HideToTray()
    {
        if (!IsVisible && !ShowInTaskbar)
        {
            return;
        }
        SaveBounds();
        ShowInTaskbar = false;
        Hide();
        HiddenToTray?.Invoke();
    }

    public void RestoreFromTray()
    {
        ShowInTaskbar = true;
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    public bool RequestRealExit(bool skipConfirm = false)
    {
        if (!skipConfirm && _vm.HasUnsavedWork)
        {
            RestoreFromTray();
            var answer = System.Windows.MessageBox.Show(
                this,
                "当前有尚未提交的开单或签收草稿，确定要彻底退出正时 WMS 吗？",
                "确认彻底退出",
                System.Windows.MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != System.Windows.MessageBoxResult.Yes)
            {
                return false;
            }
        }
        CloseWithoutPrompt();
        return true;
    }

    public void CloseWithoutPrompt()
    {
        _allowClose = true;
        SaveBounds();
        Close();
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            // 在 Closing 事件返回后再执行 Hide()，避免 WPF 在窗口关闭中拒绝修改 Visibility
            Dispatcher.BeginInvoke(HideToTray);
            return;
        }
        SaveBounds();
    }

    private void RestoreWindowBounds()
    {
        var layout = _sessionManager.Config.WindowLayout;
        if (!layout.BoundsSet || layout.Width < MinWidth || layout.Height < MinHeight)
        {
            return;
        }

        var vLeft = SystemParameters.VirtualScreenLeft;
        var vTop = SystemParameters.VirtualScreenTop;
        var vWidth = SystemParameters.VirtualScreenWidth;
        var vHeight = SystemParameters.VirtualScreenHeight;

        var width = Math.Min(layout.Width, vWidth);
        var height = Math.Min(layout.Height, vHeight);
        var left = Math.Clamp(layout.Left, vLeft, Math.Max(vLeft, vLeft + vWidth - width));
        var top = Math.Clamp(layout.Top, vTop, Math.Max(vTop, vTop + vHeight - height));

        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = width;
        Height = height;
        Left = left;
        Top = top;
        if (layout.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveBounds()
    {
        try
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : base.RestoreBounds;
            var layout = _sessionManager.Config.WindowLayout;
            layout.BoundsSet = true;
            layout.Maximized = WindowState == WindowState.Maximized;
            if (bounds.Width >= MinWidth && bounds.Height >= MinHeight)
            {
                layout.Left = bounds.Left;
                layout.Top = bounds.Top;
                layout.Width = bounds.Width;
                layout.Height = bounds.Height;
            }
            _sessionManager.SaveConfig();
        }
        catch
        {
            // ignore layout persistence errors
        }
    }
}
