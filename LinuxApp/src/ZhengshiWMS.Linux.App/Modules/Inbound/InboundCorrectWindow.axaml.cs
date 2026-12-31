using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundCorrectWindow : Window
{
    public InboundCorrectWindow() => InitializeComponent();

    public InboundCorrectWindow(InboundCorrectViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
