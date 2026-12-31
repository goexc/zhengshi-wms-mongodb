using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundReviseWindow : Window
{
    public InboundReviseWindow() => InitializeComponent();

    public InboundReviseWindow(InboundReviseViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
