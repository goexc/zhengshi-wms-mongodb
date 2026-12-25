using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundReviseWindow : FluentWindow
{
    private readonly InboundReviseViewModel _viewModel;
    private bool _isClosed;

    public InboundReviseWindow(InboundReviseViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.SavedSucceeded += OnSavedSucceeded;
        Closed += OnWindowClosed;
    }

    private void OnSavedSucceeded() { if (!_isClosed) DialogWindowHelper.SafeClose(this, true); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        PricePopover.Close();
        _viewModel.SavedSucceeded -= OnSavedSucceeded;
    }

    private void OnPriceInputMouseEnter(object sender, MouseEventArgs e)
    {
        if (_isClosed
            || _viewModel.IsSaving
            || sender is not FrameworkElement target
            || target.DataContext is not InboundReviseLineVm line)
        {
            return;
        }

        var partnerId = _viewModel.IsReturn ? _viewModel.Receipt.CustomerId : _viewModel.Receipt.SupplierId;
        if (string.IsNullOrWhiteSpace(partnerId))
        {
            return;
        }

        var title = _viewModel.IsReturn
            ? $"[{line.Name}] 历史价格与报价："
            : $"[{line.Name}] 历史入库单价：";
        var req = new PriceHistoryHoverRequest(
            CacheKey: $"inbound-revise:{_viewModel.Receipt.Type}:{partnerId}:{line.MaterialId}",
            Title: title,
            LineContext: line,
            LoadAsync: ct => _viewModel.LoadLinePriceHistoryAsync(line, ct),
            OnSelect: (ctx, tag) => _viewModel.ApplyHistoricalPrice((InboundReviseLineVm)ctx, tag),
            OnDeleteAsync: null);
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
        if (_viewModel.IsSaving)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsSaving) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
