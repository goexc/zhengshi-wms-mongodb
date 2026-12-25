using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class OutboundFinanceApproveWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly OutboundFinanceApproveViewModel _vm;
    private bool _isClosed;

    public OutboundFinanceApproveWindow(IWmsApiClient apiClient, OutboundFinanceApproveViewModel viewModel)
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
                if (!_isClosed) _vm.ErrorMessage = $"初始化核价窗失败：{ex.Message}";
            }
        };
    }

    private void OnUploadRequested() => _ = _vm.UploadAnnexPhotosAsync();
    private void OnAnnexListChanged(int idx) { if (!_isClosed) _ = ReloadViewerAsync(idx); }
    private void OnCompletedSucceeded() { if (!_isClosed) DialogWindowHelper.SafeClose(this, true); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        ReceiptZoomViewer.UploadRequested -= OnUploadRequested;
        _vm.AnnexListChanged -= OnAnnexListChanged;
        _vm.CompletedSucceeded -= OnCompletedSucceeded;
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
