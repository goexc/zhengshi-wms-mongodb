using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Partners;

public partial class PartnerEditWindow : Window
{
    public PartnerEditWindow() => InitializeComponent();

    public PartnerEditWindow(PartnerEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
