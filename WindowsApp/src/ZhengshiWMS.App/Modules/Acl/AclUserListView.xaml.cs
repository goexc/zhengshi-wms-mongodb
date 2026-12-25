using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AclUserListView : UserControl
{
    public AclUserListView()
    {
        InitializeComponent();
        Pager.PageSizeOptions = [10, 20, 50, 100];
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is AclUserListViewModel vm)
        {
            _ = vm.QueryAsync();
            e.Handled = true;
        }
    }

    private void OnPageChanged(int page, int size)
    {
        if (DataContext is AclUserListViewModel vm)
        {
            vm.PageSize = size;
            _ = vm.LoadPageAsync(page);
        }
    }
}
