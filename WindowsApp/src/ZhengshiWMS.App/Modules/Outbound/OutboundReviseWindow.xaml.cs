using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class OutboundReviseWindow : FluentWindow
{
    private readonly OutboundReviseViewModel _vm;
    private bool _isClosed;

    public OutboundReviseWindow(OutboundReviseViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;

        _vm.SavedSucceeded += OnSavedSucceeded;
        Closed += OnWindowClosed;

        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"加载出库物料失败：{ex.Message}";
            }
        };
    }

    private void OnSavedSucceeded() { if (!_isClosed) DialogWindowHelper.SafeClose(this, true); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _vm.SavedSucceeded -= OnSavedSucceeded;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.IsSubmitting)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsSubmitting) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
