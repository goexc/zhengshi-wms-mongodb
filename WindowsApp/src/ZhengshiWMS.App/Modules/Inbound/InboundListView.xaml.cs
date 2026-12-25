using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundListView : UserControl
{
    public InboundListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => ApplyColumnVisibility();
    }

    private void ApplyColumnVisibility()
    {
        if (DataContext is InboundListViewModel vm)
        {
            var vis = vm.CanViewPrice ? Visibility.Visible : Visibility.Collapsed;
            AmountColumn.Visibility = vis;
            TaxableColumn.Visibility = vis;
            PriceColumn.Visibility = vis;
            TaxModeColumn.Visibility = vis;
            SubtotalColumn.Visibility = vis;
        }
    }

    private void OnScanKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InboundListViewModel vm)
        {
            vm.ScanLookupCommand.Execute(null);
            ScanInputBox.SelectAll();
        }
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InboundListViewModel vm)
        {
            vm.QueryCommand.Execute(null);
        }
    }
}
