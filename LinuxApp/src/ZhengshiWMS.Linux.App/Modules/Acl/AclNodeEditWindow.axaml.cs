using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public partial class AclNodeEditWindow : Window
{
    public AclNodeEditWindow() => InitializeComponent();

    public AclNodeEditWindow(AclNodeEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
