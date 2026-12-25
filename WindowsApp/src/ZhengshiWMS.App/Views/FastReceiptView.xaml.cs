using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class FastReceiptView : UserControl
{
    private FastReceiptViewModel? _subscribedVm;

    public FastReceiptView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnViewUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
            _subscribedVm = null;
        }
        PricePopover.Close();
        PricePopover.InvalidateCache();

        if (e.NewValue is FastReceiptViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FastReceiptViewModel.SelectedCustomer))
        {
            PricePopover.Close();
            PricePopover.InvalidateCache();
        }
        else if (e.PropertyName is nameof(FastReceiptViewModel.CurrentStep) or nameof(FastReceiptViewModel.CanEditForm))
        {
            PricePopover.Close();
        }
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        PricePopover.Close();
    }

    private void OnAttachmentsDrop(object sender, DragEventArgs e)
    {
        if (DataContext is FastReceiptViewModel vm
            && e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            vm.AddAttachmentFiles(files);
        }
    }

    private void OnPriceInputMouseEnter(object sender, MouseEventArgs e)
    {
        if (DataContext is not FastReceiptViewModel vm
            || !vm.CanEditForm
            || !vm.HasSelectedCustomer
            || sender is not FrameworkElement target
            || target.DataContext is not FastReceiptLineItem line)
        {
            return;
        }

        var customerId = vm.SelectedCustomer!.Id;
        var req = new PriceHistoryHoverRequest(
            CacheKey: $"outbound:{customerId}:{line.MaterialId}",
            Title: $"[{line.Name}] 历史价格与报价：",
            LineContext: line,
            LoadAsync: ct => vm.LoadLinePriceHistoryAsync(line, ct),
            OnSelect: (ctx, tag) => vm.ApplyHistoricalPrice((FastReceiptLineItem)ctx, tag),
            OnDeleteAsync: (ctx, tag) => vm.DeleteHistoricalPriceAsync((FastReceiptLineItem)ctx, tag));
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
}
