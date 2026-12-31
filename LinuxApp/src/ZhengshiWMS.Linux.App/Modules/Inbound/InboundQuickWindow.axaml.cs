using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundQuickWindow : Window
{
    public InboundQuickWindow() => InitializeComponent();

    public InboundQuickWindow(InboundQuickViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
