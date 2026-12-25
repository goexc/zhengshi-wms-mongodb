using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundRemoveWindow : FluentWindow
{
    private readonly InboundRemoveViewModel _viewModel;
    private bool _isClosed;

    public InboundRemoveWindow(InboundRemoveViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.RemovedSucceeded += OnRemovedSucceeded;
        _viewModel.ReceiptMissingDetected += OnReceiptMissingDetected;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _viewModel.RefreshPreviewAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed)
                {
                    _viewModel.ErrorMessage = $"加载删除预览失败：{ex.Message}";
                }
            }
        };
    }

    private void OnRemovedSucceeded()
    {
        if (_isClosed) return;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnReceiptMissingDetected()
    {
        if (_isClosed) return;
        System.Windows.MessageBox.Show(this, "该入库单不存在或已被删除，列表将自动刷新。", "单据不存在", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _viewModel.RemovedSucceeded -= OnRemovedSucceeded;
        _viewModel.ReceiptMissingDetected -= OnReceiptMissingDetected;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsSubmitting)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsSubmitting) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
