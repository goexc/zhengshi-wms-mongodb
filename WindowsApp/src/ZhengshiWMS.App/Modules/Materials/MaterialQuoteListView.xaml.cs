using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Materials;

public partial class MaterialQuoteListView : UserControl
{
    public MaterialQuoteListView()
    {
        InitializeComponent();
        DeliveryPager.PageSizeOptions = [10, 20, 30, 50];
        QuotePager.PageSizeOptions = [10, 20, 50];
    }

    private void OnDeliveryFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MaterialQuoteListViewModel vm)
        {
            _ = vm.QueryDeliveriesAsync();
            e.Handled = true;
        }
    }

    private void OnDeliveryPageChanged(int page, int size)
    {
        if (DataContext is MaterialQuoteListViewModel vm)
        {
            vm.DeliveryPageSize = size;
            _ = vm.LoadDeliveriesAsync(page);
        }
    }

    private void OnQuoteFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MaterialQuoteListViewModel vm)
        {
            _ = vm.QueryQuotesAsync();
            e.Handled = true;
        }
    }

    private void OnQuotePageChanged(int page, int size)
    {
        if (DataContext is MaterialQuoteListViewModel vm)
        {
            vm.QuotePageSize = size;
            _ = vm.LoadQuotesAsync(page);
        }
    }
}
