using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public partial class AclAppVersionEditWindow : Window
{
    public AclAppVersionEditWindow() => InitializeComponent();

    public AclAppVersionEditWindow(AclAppVersionEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
