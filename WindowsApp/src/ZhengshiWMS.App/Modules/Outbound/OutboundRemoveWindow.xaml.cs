using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class OutboundRemoveWindow : FluentWindow
{
    private readonly OutboundRemoveViewModel _vm;
    private bool _isClosed;

    public bool OrderWasMissing { get; private set; }

    public OutboundRemoveWindow(OutboundRemoveViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;

        _vm.RemovedSucceeded += OnRemovedSucceeded;
        _vm.OrderMissingDetected += OnOrderMissingDetected;
        Closed += OnWindowClosed;

        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.RefreshPreviewAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed)
                {
                    _vm.ErrorMessage = $"加载删除预览失败：{ex.Message}";
                }
            }
        };
    }

    private void OnRemovedSucceeded()
    {
        if (_isClosed) return;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnOrderMissingDetected()
    {
        if (_isClosed) return;
        OrderWasMissing = true;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _vm.RemovedSucceeded -= OnRemovedSucceeded;
        _vm.OrderMissingDetected -= OnOrderMissingDetected;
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
