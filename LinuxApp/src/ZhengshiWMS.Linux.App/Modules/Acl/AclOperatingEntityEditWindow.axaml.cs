using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public partial class AclOperatingEntityEditWindow : Window
{
    public AclOperatingEntityEditWindow() => InitializeComponent();

    public AclOperatingEntityEditWindow(AclOperatingEntityEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
