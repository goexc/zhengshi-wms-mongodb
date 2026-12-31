using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Partners;

public partial class PartnerLedgerWindow : Window
{
    public PartnerLedgerWindow() => InitializeComponent();

    public PartnerLedgerWindow(PartnerLedgerViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += changed => Close(changed);
        Opened += async (_, _) => await vm.LoadPageAsync();
    }
}
