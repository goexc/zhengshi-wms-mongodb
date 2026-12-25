using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundFinanceApproveWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly InboundFinanceApproveViewModel _vm;
    private bool _isClosed;

    public InboundFinanceApproveWindow(IWmsApiClient apiClient, InboundFinanceApproveViewModel viewModel)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _vm = viewModel;
        DataContext = viewModel;

        ReceiptZoomViewer.UploadRequested += OnUploadRequested;
        _vm.AnnexListChanged += OnAnnexListChanged;
        _vm.CompletedSucceeded += OnCompletedSucceeded;
        Closed += OnWindowClosed;

        Loaded += async (_, _) =>
        {
            try
            {
                var loadViewer = ReloadViewerAsync(0);
                var initVm = _vm.InitializeAsync();
                await Task.WhenAll(loadViewer, initVm);
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"初始化核价台失败：{ex.Message}";
            }
        };
    }

    private void OnUploadRequested() => _ = _vm.UploadAnnexPhotosAsync();
    private void OnAnnexListChanged(int idx) { if (!_isClosed) _ = ReloadViewerAsync(idx); }
    private void OnCompletedSucceeded() { if (!_isClosed) DialogWindowHelper.SafeClose(this, true); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        PricePopover.Close();
        ReceiptZoomViewer.UploadRequested -= OnUploadRequested;
        _vm.AnnexListChanged -= OnAnnexListChanged;
        _vm.CompletedSucceeded -= OnCompletedSucceeded;
    }

    private void OnPriceInputMouseEnter(object sender, MouseEventArgs e)
    {
        if (_isClosed
            || _vm.IsBusy
            || sender is not FrameworkElement target
            || target.DataContext is not InboundFinanceApproveLineVm line)
        {
            return;
        }

        var partnerId = _vm.IsReturn ? _vm.Receipt.CustomerId : _vm.Receipt.SupplierId;
        if (string.IsNullOrWhiteSpace(partnerId))
        {
            return;
        }

        var title = _vm.IsReturn
            ? $"[{line.Name}] 历史价格与报价："
            : $"[{line.Name}] 历史入库单价：";
        var req = new PriceHistoryHoverRequest(
            CacheKey: $"inbound-approve:{_vm.Receipt.Type}:{partnerId}:{line.MaterialId}",
            Title: title,
            LineContext: line,
            LoadAsync: ct => _vm.LoadLinePriceHistoryAsync(line, ct),
            OnSelect: (ctx, tag) => _vm.ApplyHistoricalPrice((InboundFinanceApproveLineVm)ctx, tag),
            OnDeleteAsync: _vm.IsReturn
                ? (ctx, tag) => _vm.DeleteHistoricalPriceAsync((InboundFinanceApproveLineVm)ctx, tag)
                : null);
        PricePopover.BeginHover(target, req);
    }

    private void OnPriceInputMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement target)
        {
            PricePopover.EndHover(target);
        }
    }

    private void OnPriceInputPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && PricePopover.IsOpen)
        {
            PricePopover.Close();
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.IsSubmitting || _vm.IsRejecting || _vm.IsUploading)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private Task ReloadViewerAsync(int startIndex)
        => ReceiptZoomViewer.LoadReferencesAsync(_apiClient, _vm.AnnexList.ToList(), startIndex);

    private void OnRemoveCurrentAnnexClick(object sender, RoutedEventArgs e)
    {
        if (_vm.AnnexList.Count == 0) return;
        _vm.RemoveCurrentAnnexCommand.Execute(ReceiptZoomViewer.CurrentIndex);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsSubmitting || _vm.IsRejecting || _vm.IsUploading) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
