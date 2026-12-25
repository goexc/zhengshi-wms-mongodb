using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class SupplierListView : UserControl
{
    public SupplierListView()
    {
        InitializeComponent();
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is SupplierListViewModel vm)
        {
            _ = vm.SearchAsync();
            e.Handled = true;
        }
    }
}
