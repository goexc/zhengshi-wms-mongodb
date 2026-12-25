using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Controls;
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
        _vm.PriceHistoryInvalidated += OnPriceHistoryInvalidated;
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

    private void OnPriceHistoryInvalidated(string materialId)
    {
        if (!string.IsNullOrWhiteSpace(_vm.Order.CustomerId) && !string.IsNullOrWhiteSpace(materialId))
        {
            PricePopover.InvalidateCache($"outbound:{_vm.Order.CustomerId}:{materialId}");
        }
        else
        {
            PricePopover.InvalidateCache();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        PricePopover.Close();
        _vm.SavedSucceeded -= OnSavedSucceeded;
        _vm.PriceHistoryInvalidated -= OnPriceHistoryInvalidated;
    }

    private void OnPriceInputMouseEnter(object sender, MouseEventArgs e)
    {
        if (_isClosed
            || _vm.IsBusy
            || string.IsNullOrWhiteSpace(_vm.Order.CustomerId)
            || sender is not FrameworkElement target
            || target.DataContext is not ReviseLineVm line)
        {
            return;
        }

        var req = new PriceHistoryHoverRequest(
            CacheKey: $"outbound:{_vm.Order.CustomerId}:{line.MaterialId}",
            Title: $"[{line.Name}] 历史价格与报价：",
            LineContext: line,
            LoadAsync: ct => _vm.LoadLinePriceHistoryAsync(line, ct),
            OnSelect: (ctx, tag) => _vm.ApplyHistoricalPriceToLine((ReviseLineVm)ctx, tag),
            OnDeleteAsync: (ctx, tag) => _vm.DeleteHistoricalPriceForLineAsync((ReviseLineVm)ctx, tag));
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
