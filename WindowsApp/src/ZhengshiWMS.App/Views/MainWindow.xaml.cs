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
    private bool _skipClosePrompt;

    public MainWindow(MainViewModel vm, SessionManager sessionManager)
    {
        InitializeComponent();
        _vm = vm;
        _sessionManager = sessionManager;
        DataContext = _vm;

        RestoreWindowBounds();
        Loaded += async (_, _) => await _vm.InitializeAsync();
        Closing += OnMainWindowClosing;
    }

    public void CloseWithoutPrompt()
    {
        _skipClosePrompt = true;
        Close();
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_skipClosePrompt && _vm.HasUnsavedWork)
        {
            var answer = System.Windows.MessageBox.Show(
                this,
                "当前有尚未提交的开单或签收草稿，确认关闭正时 WMS 客户端吗？",
                "确认关闭",
                System.Windows.MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != System.Windows.MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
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
