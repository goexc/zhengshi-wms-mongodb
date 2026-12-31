using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public partial class AcceptanceEditWindow : Window
{
    public AcceptanceEditWindow() => InitializeComponent();

    public AcceptanceEditWindow(AcceptanceEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
