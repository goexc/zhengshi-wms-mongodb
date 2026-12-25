using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class CarrierListView : UserControl
{
    public CarrierListView()
    {
        InitializeComponent();
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is CarrierListViewModel vm)
        {
            _ = vm.SearchAsync();
            e.Handled = true;
        }
    }
}
