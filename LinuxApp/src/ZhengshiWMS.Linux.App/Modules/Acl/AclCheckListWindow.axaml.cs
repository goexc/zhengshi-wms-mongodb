using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public partial class AclCheckListWindow : Window
{
    public AclCheckListWindow() => InitializeComponent();

    public AclCheckListWindow(AclCheckListViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
