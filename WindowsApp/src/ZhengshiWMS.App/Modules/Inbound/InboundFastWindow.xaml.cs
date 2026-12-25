using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundFastWindow : FluentWindow
{
    private readonly InboundFastViewModel _vm;
    private bool _isClosed;

    public string CreatedCode { get; private set; } = string.Empty;

    public InboundFastWindow(InboundFastViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;

        FastAnnexManager.FilesDropped += OnFilesDropped;
        _vm.SavedSucceeded += OnSavedSucceeded;
        _vm.PropertyChanged += OnVmPropertyChanged;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"加载基础资料失败：{ex.Message}";
            }
        };
    }

    private async void OnFilesDropped(IReadOnlyList<string> files)
    {
        try
        {
            await _vm.HandleDroppedFilesAsync(files);
        }
        catch (Exception ex)
        {
            if (!_isClosed) _vm.ErrorMessage = $"上传拖拽图片失败：{ex.Message}";
        }
    }

    private void OnSavedSucceeded(string code)
    {
        if (_isClosed) return;
        CreatedCode = code;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InboundFastViewModel.SelectedType)
            or nameof(InboundFastViewModel.SelectedSupplier)
            or nameof(InboundFastViewModel.SelectedCustomer))
        {
            PricePopover.Close();
            PricePopover.InvalidateCache();
        }
        else if (e.PropertyName is nameof(InboundFastViewModel.ActiveStep) or nameof(InboundFastViewModel.CanSubmit))
        {
            PricePopover.Close();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        PricePopover.Close();
        FastAnnexManager.FilesDropped -= OnFilesDropped;
        _vm.SavedSucceeded -= OnSavedSucceeded;
        _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm.Dispose();
    }

    private void OnPriceInputMouseEnter(object sender, MouseEventArgs e)
    {
        if (_isClosed
            || !_vm.CanSubmit
            || !_vm.HasPartner
            || sender is not FrameworkElement target
            || target.DataContext is not FastInboundLineVm line)
        {
            return;
        }

        var title = _vm.IsReturn
            ? $"[{line.Name}] 历史价格与报价："
            : $"[{line.Name}] 历史入库单价：";
        var req = new PriceHistoryHoverRequest(
            CacheKey: $"inbound:{_vm.SelectedType}:{_vm.SelectedPartnerId}:{line.MaterialId}",
            Title: title,
            LineContext: line,
            LoadAsync: ct => _vm.LoadLinePriceHistoryAsync(line, ct),
            OnSelect: (ctx, tag) => _vm.ApplyHistoricalPrice((FastInboundLineVm)ctx, tag),
            OnDeleteAsync: _vm.IsReturn
                ? (ctx, tag) => _vm.DeleteHistoricalPriceAsync((FastInboundLineVm)ctx, tag)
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
        if (_vm.IsSubmitting || _vm.IsUploading)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsSubmitting || _vm.IsUploading) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
