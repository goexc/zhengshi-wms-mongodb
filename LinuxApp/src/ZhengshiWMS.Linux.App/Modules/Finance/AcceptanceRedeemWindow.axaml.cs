using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public partial class AcceptanceRedeemWindow : Window
{
    public AcceptanceRedeemWindow() => InitializeComponent();

    public AcceptanceRedeemWindow(AcceptanceRedeemViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
