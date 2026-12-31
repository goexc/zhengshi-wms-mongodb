using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public partial class AclUserEditWindow : Window
{
    public AclUserEditWindow() => InitializeComponent();

    public AclUserEditWindow(AclUserEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
