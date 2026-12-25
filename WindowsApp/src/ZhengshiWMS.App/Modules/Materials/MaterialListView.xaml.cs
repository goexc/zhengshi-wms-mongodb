using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Materials;

public partial class MaterialListView : UserControl
{
    public MaterialListView()
    {
        InitializeComponent();
        Pager.PageSizeOptions = [10, 20, 30, 50];
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MaterialListViewModel vm)
        {
            _ = vm.QueryAsync();
            e.Handled = true;
        }
    }

    private void OnPageChanged(int page, int size)
    {
        if (DataContext is MaterialListViewModel vm)
        {
            vm.PageSize = size;
            _ = vm.LoadPageAsync(page);
        }
    }
}
