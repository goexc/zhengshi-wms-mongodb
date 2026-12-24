using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class OutboundListView : UserControl
{
    public OutboundListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => ApplyColumnVisibility();
    }

    private void ApplyColumnVisibility()
    {
        if (DataContext is OutboundListViewModel vm)
        {
            var vis = vm.ShowPriceColumn ? Visibility.Visible : Visibility.Collapsed;
            AmountColumn.Visibility = vis;
            PriceColumn.Visibility = vis;
        }
    }

    private void OnScanKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is OutboundListViewModel vm)
        {
            vm.ScanLookupCommand.Execute(null);
            ScanInputBox.SelectAll();
        }
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is OutboundListViewModel vm)
        {
            vm.QueryCommand.Execute(null);
        }
    }
}
