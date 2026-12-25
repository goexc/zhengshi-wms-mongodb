using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class CustomerListView : UserControl
{
    public CustomerListView()
    {
        InitializeComponent();
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is CustomerListViewModel vm)
        {
            _ = vm.SearchAsync();
            e.Handled = true;
        }
    }
}
