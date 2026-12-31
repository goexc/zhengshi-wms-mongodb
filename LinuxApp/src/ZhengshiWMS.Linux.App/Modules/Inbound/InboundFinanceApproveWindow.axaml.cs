using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundFinanceApproveWindow : Window
{
    public InboundFinanceApproveWindow() => InitializeComponent();

    public InboundFinanceApproveWindow(InboundFinanceApproveViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
        Closed += (_, _) => vm.Dispose();
    }
}
