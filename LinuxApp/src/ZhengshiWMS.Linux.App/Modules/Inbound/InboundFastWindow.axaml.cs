using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundFastWindow : Window
{
    public InboundFastWindow() => InitializeComponent();

    public InboundFastWindow(InboundFastViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
